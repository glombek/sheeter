using Sheeter.Core.Templating;
using Xunit;

namespace Sheeter.Core.Tests.Templating;

public class TemplateValidatorTests
{
    [Fact]
    public void Validate_WellFormedTemplate_IsValid()
    {
        var result = TemplateValidator.Validate("Hello {{ name }}, {{ if vip }}VIP{{ end }}");

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Validate_MalformedTemplate_ReportsErrors()
    {
        var result = TemplateValidator.Validate("{{ if vip }} unclosed");

        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }
}
