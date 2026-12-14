namespace LeakFindr.Core.Secrets;

/// <summary>The one method both front ends hand a typed secret to.</summary>
public sealed class SecretEntry(ISecretStore store)
{
    /// <summary>Stores what was typed and zeroes the characters, whether or not storing works.</summary>
    public void Save(SecretName name, Span<char> typed)
    {
        using SecretBytes secret = SecretBytes.TakeFrom(typed);
        if (secret.Length == 0)
            throw new ArgumentException("Nothing was entered.", nameof(typed));
        store.Write(name, secret);
    }
}
