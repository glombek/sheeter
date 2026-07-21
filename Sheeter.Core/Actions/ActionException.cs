namespace Sheeter.Core.Actions;

public sealed class ActionException : Exception
{
    public ActionException(string message) : base(message)
    {
    }
}
