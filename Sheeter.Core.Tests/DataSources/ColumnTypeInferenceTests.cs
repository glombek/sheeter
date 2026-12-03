using Sheeter.Core.DataSources;
using Sheeter.Core.Model;
using Xunit;

namespace Sheeter.Core.Tests.DataSources;

public class ColumnTypeInferenceTests
{
    [Fact]
    public void AllNumbers_InfersNumber()
    {
        var type = ColumnTypeInference.Infer([1.0, 2.0, 3.0]);
        Assert.Equal(ColumnType.Number, type);
    }

    [Fact]
    public void AllDates_InfersDate()
    {
        var type = ColumnTypeInference.Infer([new DateTime(2024, 1, 1), new DateTime(2024, 2, 1)]);
        Assert.Equal(ColumnType.Date, type);
    }

    [Fact]
    public void AllBooleans_InfersBoolean()
    {
        var type = ColumnTypeInference.Infer([true, false, true]);
        Assert.Equal(ColumnType.Boolean, type);
    }

    [Fact]
    public void MixedTypes_InfersString()
    {
        var type = ColumnTypeInference.Infer([1.0, "hello", new DateTime(2024, 1, 1)]);
        Assert.Equal(ColumnType.String, type);
    }

    [Fact]
    public void AllNull_InfersString()
    {
        var type = ColumnTypeInference.Infer([null, null]);
        Assert.Equal(ColumnType.String, type);
    }

    [Fact]
    public void NullsIgnoredAmongTypedValues()
    {
        var type = ColumnTypeInference.Infer([1.0, null, 2.0]);
        Assert.Equal(ColumnType.Number, type);
    }

    [Fact]
    public void IsMixed_DifferentKindsOfValues_IsTrue()
    {
        Assert.True(ColumnTypeInference.IsMixed([1.0, "n/a", null, 2.0]));
        Assert.True(ColumnTypeInference.IsMixed([new DateTime(2024, 1, 1), "soon"]));
    }

    [Fact]
    public void IsMixed_OneKindOfValueOrBlanks_IsFalse()
    {
        Assert.False(ColumnTypeInference.IsMixed([1.0, null, 2L, 3]));
        Assert.False(ColumnTypeInference.IsMixed(["a", "b"]));
        Assert.False(ColumnTypeInference.IsMixed([null, null]));
        Assert.False(ColumnTypeInference.IsMixed([]));
    }
}
