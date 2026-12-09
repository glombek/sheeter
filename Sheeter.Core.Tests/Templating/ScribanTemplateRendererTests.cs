using Sheeter.Core.Templating;
using Xunit;

namespace Sheeter.Core.Tests.Templating;

public class ScribanTemplateRendererTests
{
    private readonly ScribanTemplateRenderer _renderer = new();

    [Fact]
    public void Render_SubstitutesVariables()
    {
        var result = _renderer.Render(
            "Hello {{ name }}, you have {{ count }} items.",
            new Dictionary<string, object?> { ["name"] = "Alice", ["count"] = 3.0 });

        Assert.Equal("Hello Alice, you have 3 items.", result);
    }

    [Fact]
    public void Render_DottedKey_ExposesSourceAsNestedObject()
    {
        // Merged join columns are keyed as a single literal "SourceName.ColumnName" string; a
        // template referencing that same qualified name should resolve it as nested member
        // access rather than erroring on a nonexistent "SourceName" variable.
        var result = _renderer.Render(
            "Hi {{ Customers.Name }}, order for {{ Orders.Email }}",
            new Dictionary<string, object?>
            {
                ["Customers.Name"] = "Alice",
                ["Orders.Email"] = "alice@example.com",
            });

        Assert.Equal("Hi Alice, order for alice@example.com", result);
    }

    [Fact]
    public void Render_SpacedColumnName_NormalizesToUnderscore()
    {
        // Spreadsheet headers routinely contain spaces, which aren't valid in a bare Scriban
        // reference (`{{ Customer Name }}` fails to parse) — normalize to underscores so every
        // field is reachable as a plain identifier.
        var result = _renderer.Render(
            "Hi {{ Customer_Name }}",
            new Dictionary<string, object?> { ["Customer Name"] = "Alice" });

        Assert.Equal("Hi Alice", result);
    }

    [Fact]
    public void Render_SpacedDottedColumnName_NormalizesBothSegments()
    {
        var result = _renderer.Render(
            "Hi {{ Order_Details.Customer_Name }}",
            new Dictionary<string, object?> { ["Order Details.Customer Name"] = "Alice" });

        Assert.Equal("Hi Alice", result);
    }

    [Theory]
    [InlineData("Name", "Name")]
    [InlineData("First Name", "First_Name")]
    [InlineData("Customers.First Name", "Customers.First_Name")]
    [InlineData("Order Details.Unit.Price", "Order_Details.Unit_Price")]
    [InlineData("2024 Sales.Q1-Total", "_2024_Sales.Q1_Total")]
    public void ToTemplateReference_MatchesHowRenderExposesTheField(string fieldName, string expected)
    {
        var reference = ScribanTemplateRenderer.ToTemplateReference(fieldName);

        Assert.Equal(expected, reference);
        Assert.Equal(
            "[Alice]",
            _renderer.Render($"[{{{{ {reference} }}}}]", new Dictionary<string, object?> { [fieldName] = "Alice" }));
    }

    [Fact]
    public void Render_UnqualifiedReferenceToDottedField_RendersEmpty()
    {
        var result = _renderer.Render(
            "[{{ Name }}]",
            new Dictionary<string, object?> { ["Customers.Name"] = "Alice" });

        Assert.Equal("[]", result);
    }

    [Fact]
    public void Render_MissingVariable_RendersEmpty()
    {
        var result = _renderer.Render("Hello {{ name }}!", new Dictionary<string, object?>());

        Assert.Equal("Hello !", result);
    }

    [Fact]
    public void Render_NullVariable_RendersEmpty()
    {
        var result = _renderer.Render(
            "Value: [{{ value }}]",
            new Dictionary<string, object?> { ["value"] = null });

        Assert.Equal("Value: []", result);
    }

    [Fact]
    public void Render_SupportsConditionalsAndLoops()
    {
        var result = _renderer.Render(
            "{{ for item in items }}{{ item }},{{ end }}",
            new Dictionary<string, object?> { ["items"] = new List<object?> { "a", "b", "c" } });

        Assert.Equal("a,b,c,", result);
    }

    [Fact]
    public void Render_InvalidSyntax_ThrowsTemplateException()
    {
        Assert.Throws<TemplateException>(() => _renderer.Render("{{ if }}", new Dictionary<string, object?>()));
    }

    [Fact]
    public void Render_DoesNotExposeArbitraryDotNetMembers()
    {
        var variables = new Dictionary<string, object?> { ["obj"] = new object() };

        // Scriban only sees the plain values we hand it (via ScriptObject), never live .NET
        // objects with reflectable members/methods — this is the sandboxing the template
        // renderer must preserve since templates are user-authored and saved to disk.
        var result = _renderer.Render("{{ obj.get_type }}", variables);

        Assert.Equal(string.Empty, result);
    }
}
