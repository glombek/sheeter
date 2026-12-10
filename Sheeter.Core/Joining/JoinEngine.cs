using Sheeter.Core.Model;

namespace Sheeter.Core.Joining;

/// <summary>
/// Executes a <see cref="JoinNode"/> tree into a single flattened <see cref="MergeResult"/>.
/// Column names from both sides are always qualified as "{SourceName}.{ColumnName}" so that
/// chained joins never produce ambiguous column names.
/// </summary>
public static class JoinEngine
{
    public static JoinExecutionResult Execute(JoinNode node)
    {
        var (leftColumns, leftRows) = Resolve(node.Left);
        var (rightColumns, rightRows) = Resolve(node.Right);

        if (leftColumns.All(c => c.Name != node.LeftKeyField))
        {
            throw new JoinException($"Left key field '{node.LeftKeyField}' was not found among the left source's columns.");
        }

        if (rightColumns.All(c => c.Name != node.RightKeyField))
        {
            throw new JoinException($"Right key field '{node.RightKeyField}' was not found among the right source's columns.");
        }

        var rightLookup = new Dictionary<string, List<MergedRow>>();
        foreach (var row in rightRows)
        {
            var key = JoinKeyNormalizer.Normalize(row[node.RightKeyField]);
            if (key is null)
            {
                continue;
            }

            if (!rightLookup.TryGetValue(key, out var group))
            {
                group = [];
                rightLookup[key] = group;
            }

            group.Add(row);
        }

        var duplicateGroupCount = rightLookup.Values.Count(g => g.Count > 1);
        if (node.DuplicateKeyMode == DuplicateKeyMode.Error && duplicateGroupCount > 0)
        {
            throw new JoinException(
                $"Right side has {duplicateGroupCount} duplicate join key group(s) for field '{node.RightKeyField}', " +
                "and duplicates are set to 'Stop with an error'. Choose 'One row per match' or 'First match only' to allow them.");
        }

        var mergedColumns = leftColumns.Concat(rightColumns).ToList();
        var mergedRows = new List<MergedRow>();
        var matchedRightKeys = new HashSet<string>();
        var leftUnmatchedCount = 0;
        var matchedRowCount = 0;

        foreach (var leftRow in leftRows)
        {
            var key = JoinKeyNormalizer.Normalize(leftRow[node.LeftKeyField]);
            var hasMatch = key is not null && rightLookup.TryGetValue(key, out var matches) && matches.Count > 0;

            if (!hasMatch)
            {
                leftUnmatchedCount++;
                if (node.JoinType == JoinType.Left)
                {
                    mergedRows.Add(MergeRows(leftRow, null, rightColumns));
                }

                continue;
            }

            matchedRightKeys.Add(key!);
            var effectiveMatches = node.DuplicateKeyMode == DuplicateKeyMode.FirstMatch
                ? (IReadOnlyList<MergedRow>)[rightLookup[key!][0]]
                : rightLookup[key!];

            foreach (var rightRow in effectiveMatches)
            {
                mergedRows.Add(MergeRows(leftRow, rightRow, rightColumns));
                matchedRowCount++;
            }
        }

        var rightUnmatchedCount = rightLookup
            .Where(kv => !matchedRightKeys.Contains(kv.Key))
            .Sum(kv => kv.Value.Count);

        var stats = new JoinStats
        {
            LeftRowCount = leftRows.Count,
            RightRowCount = rightRows.Count,
            MatchedRowCount = matchedRowCount,
            LeftUnmatchedRowCount = leftUnmatchedCount,
            RightUnmatchedRowCount = rightUnmatchedCount,
            DuplicateRightKeyGroupCount = duplicateGroupCount,
        };

        return new JoinExecutionResult
        {
            Result = new MergeResult(mergedColumns, mergedRows),
            Stats = stats,
        };
    }

    private static MergedRow MergeRows(MergedRow left, MergedRow? right, IReadOnlyList<ColumnInfo> rightColumns)
    {
        var fields = new Dictionary<string, object?>(left.Fields, StringComparer.OrdinalIgnoreCase);
        if (right is not null)
        {
            foreach (var (name, value) in right.Fields)
            {
                fields[name] = value;
            }
        }
        else
        {
            foreach (var column in rightColumns)
            {
                fields[column.Name] = null;
            }
        }

        return new MergedRow(fields);
    }

    private static (IReadOnlyList<ColumnInfo> Columns, List<MergedRow> Rows) Resolve(JoinSource source)
    {
        switch (source)
        {
            case DataSourceJoinSource dataSourceJoin:
                var sourceName = dataSourceJoin.DataSource.Name;
                var columns = dataSourceJoin.DataSource.Columns
                    .Select(c => new ColumnInfo($"{sourceName}.{c.Name}", c.Type))
                    .ToList();
                var rows = dataSourceJoin.DataSource.Rows
                    .Select(r => new MergedRow(
                        r.ToDictionary(kv => $"{sourceName}.{kv.Key}", kv => kv.Value, StringComparer.OrdinalIgnoreCase)))
                    .ToList();
                return (columns, rows);

            case NestedJoinSource nestedJoin:
                var executed = Execute(nestedJoin.Node);
                return (executed.Result.Columns, executed.Result.Rows.ToList());

            default:
                throw new NotSupportedException($"Unsupported join source type '{source.GetType().Name}'.");
        }
    }
}
