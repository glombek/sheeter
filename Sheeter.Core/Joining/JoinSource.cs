using Sheeter.Core.DataSources;

namespace Sheeter.Core.Joining;

/// <summary>
/// One side of a <see cref="JoinNode"/>: either a raw loaded <see cref="DataSource"/> or the
/// result of another nested join, allowing joins to be chained (join result of A+B against C).
/// </summary>
public abstract class JoinSource
{
    public static JoinSource From(DataSource dataSource) => new DataSourceJoinSource(dataSource);

    public static JoinSource From(JoinNode node) => new NestedJoinSource(node);
}

public sealed class DataSourceJoinSource(DataSource dataSource) : JoinSource
{
    public DataSource DataSource { get; } = dataSource;
}

public sealed class NestedJoinSource(JoinNode node) : JoinSource
{
    public JoinNode Node { get; } = node;
}
