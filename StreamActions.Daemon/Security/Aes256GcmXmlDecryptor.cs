/*
 * This file is part of StreamActions.
 * Copyright © 2019-2026 StreamActions Team (streamactions.github.io)
 *
 * StreamActions is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * StreamActions is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with StreamActions.  If not, see <https://www.gnu.org/licenses/>.
 */

using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace StreamActions.Daemon.Security;

/// <summary>
/// Decrypts ASP.NET Core Data Protection key-ring XML elements encrypted by <see cref="Aes256GcmXmlEncryptor"/>.
/// </summary>
internal sealed class Aes256GcmXmlDecryptor : IXmlDecryptor
{
    /// <summary>
    /// Root key store supplying the 256-bit master key material.
    /// </summary>
    private readonly DataProtectionRootKeyStore _keyStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="Aes256GcmXmlDecryptor"/> class for ASP.NET Core Data Protection activation.
    /// </summary>
    /// <param name="services">The application service provider.</param>
    public Aes256GcmXmlDecryptor(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        this._keyStore = services.GetRequiredService<DataProtectionRootKeyStore>();
    }

    /// <inheritdoc />
    public XElement Decrypt(XElement encryptedElement)
    {
        ArgumentNullException.ThrowIfNull(encryptedElement);

        string? version = encryptedElement.Attribute("version")?.Value;
        if (!string.Equals(version, "1", StringComparison.Ordinal))
        {
            throw new CryptographicException($"Unsupported AES-256-GCM encrypted key version '{version ?? "<missing>"}'.");
        }

        byte[] salt = DecodeRequiredElement(encryptedElement, "salt", Aes256GcmXmlEncryptor.SaltSizeBytes);
        byte[] nonce = DecodeRequiredElement(encryptedElement, "nonce", Aes256GcmXmlEncryptor.NonceSizeBytes);
        byte[] tag = DecodeRequiredElement(encryptedElement, "tag", Aes256GcmXmlEncryptor.TagSizeBytes);
        byte[] ciphertext = DecodeRequiredElement(encryptedElement, "ciphertext", expectedLength: null);

        byte[] activeKey = new byte[DataProtectionRootKeyStore.KeySizeBytes];
        byte[] previousKey = new byte[DataProtectionRootKeyStore.KeySizeBytes];

        try
        {
            this._keyStore.CopyKeyBytes(activeKey);
            try
            {
                return DecryptWithRootKey(salt, nonce, tag, ciphertext, activeKey);
            }
            catch (AuthenticationTagMismatchException) when (this._keyStore.TryCopyPreviousKeyBytes(previousKey))
            {
                return DecryptWithRootKey(salt, nonce, tag, ciphertext, previousKey);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(activeKey);
            CryptographicOperations.ZeroMemory(previousKey);
        }
    }

    /// <summary>
    /// Decrypts the ciphertext components using <paramref name="rootKey"/> and parses the resulting XML element.
    /// </summary>
    /// <param name="salt">The HKDF salt bytes.</param>
    /// <param name="nonce">The AES-GCM nonce bytes.</param>
    /// <param name="tag">The AES-GCM authentication tag bytes.</param>
    /// <param name="ciphertext">The encrypted XML payload bytes.</param>
    /// <param name="rootKey">The 32-byte root key material.</param>
    /// <returns>The decrypted <see cref="XElement"/>.</returns>
    private static XElement DecryptWithRootKey(
        byte[] salt,
        byte[] nonce,
        byte[] tag,
        byte[] ciphertext,
        ReadOnlySpan<byte> rootKey)
    {
        byte[] derivedKey = new byte[Aes256GcmXmlEncryptor.DerivedKeySizeBytes];
        byte[] plaintextBytes = new byte[ciphertext.Length];

        try
        {
            HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                rootKey,
                derivedKey,
                salt,
                Aes256GcmXmlEncryptor.DomainContext);

            using AesGcm aesGcm = new(derivedKey, Aes256GcmXmlEncryptor.TagSizeBytes);
            aesGcm.Decrypt(nonce, ciphertext, tag, plaintextBytes, Aes256GcmXmlEncryptor.DomainContext);

            string plaintextXml = Encoding.UTF8.GetString(plaintextBytes);
            return XElement.Parse(plaintextXml);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derivedKey);
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    /// <summary>
    /// Reads and Base64-decodes a required child element, optionally enforcing an exact byte length.
    /// </summary>
    /// <param name="parent">The encrypted XML container element.</param>
    /// <param name="elementName">The child element name.</param>
    /// <param name="expectedLength">The expected byte length, or <see langword="null"/> for variable-length elements.</param>
    /// <returns>The decoded byte array.</returns>
    private static byte[] DecodeRequiredElement(XElement parent, string elementName, int? expectedLength)
    {
        XElement? child = parent.Element(elementName);
        if (child is null || string.IsNullOrWhiteSpace(child.Value))
        {
            throw new CryptographicException($"Encrypted key XML is missing required '{elementName}' element.");
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(child.Value.Trim());
        }
        catch (FormatException ex)
        {
            throw new CryptographicException($"Encrypted key XML element '{elementName}' does not contain valid Base64 data.", ex);
        }

        return expectedLength.HasValue && bytes.Length != expectedLength.Value
            ? throw new CryptographicException($"Encrypted key XML element '{elementName}' must be {expectedLength.Value} bytes, but was {bytes.Length} bytes.")
            : bytes;
    }
}
