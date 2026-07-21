namespace Sheeter.Core.Templating;

public sealed class TemplateException : Exception
{
    public TemplateException(string message) : base(message)
    {
    }
}
