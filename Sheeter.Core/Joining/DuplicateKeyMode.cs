namespace Sheeter.Core.Joining;

/// <summary>
/// How to handle a join key that matches more than one row on the right side of a join.
/// This must be an explicit, chosen behavior rather than an accident of implementation.
/// </summary>
public enum DuplicateKeyMode
{
    /// <summary>Throw a <see cref="JoinException"/> if any right-side key matches more than one row.</summary>
    Error,

    /// <summary>Use only the first right-side row encountered for a duplicated key.</summary>
    FirstMatch,

    /// <summary>Emit one merged row per matching right-side row (cross-product for that key).</summary>
    RowMultiplication,
}
