namespace LeakFindr.Core.Secrets;

/// <summary>
/// What a stored secret is called. Names are shown by the operating system's own tools, so they hold a kind and
/// an id, never anything secret. The store adds the sandbox or live prefix.
/// </summary>
public readonly record struct SecretName
{
    private const int MaxLength = 100;

    public SecretName(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        // The value stays out of the message: whoever passes a secret here by mistake must not see it logged.
        if (value.Length > MaxLength || !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/'))
            throw new ArgumentException("A secret's name is up to 100 ASCII letters, digits, '-', '_', '.' and '/'.", nameof(value));
        Value = value;
    }

    public string Value => field ?? throw new InvalidOperationException("This secret name is empty.");

    public override string ToString() => Value;
}
