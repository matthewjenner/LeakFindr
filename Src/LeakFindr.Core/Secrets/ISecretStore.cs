namespace LeakFindr.Core.Secrets;

/// <summary>The operating system's credential store: the only place secrets are kept.</summary>
public interface ISecretStore
{
    /// <summary>Stores a secret, replacing one with the same name.</summary>
    void Write(SecretName name, SecretBytes secret);

    /// <summary>Reads a secret, or null if there is none. The caller disposes it right after use.</summary>
    SecretBytes? Read(SecretName name);

    /// <summary>Deletes a secret. False if there was none.</summary>
    bool Delete(SecretName name);

    /// <summary>The names of this store's secrets, never their values.</summary>
    IReadOnlyList<SecretName> List();
}
