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
/// Encrypts ASP.NET Core Data Protection key-ring XML elements using AES-256-GCM with per-encryption HKDF-SHA256 subkeys.
/// </summary>
internal sealed class Aes256GcmXmlEncryptor : IXmlEncryptor
{
    /// <summary>
    /// HKDF salt length in bytes.
    /// </summary>
    public const int SaltSizeBytes = 32;

    /// <summary>
    /// AES-GCM nonce length in bytes.
    /// </summary>
    public const int NonceSizeBytes = 12;

    /// <summary>
    /// AES-GCM authentication tag length in bytes.
    /// </summary>
    public const int TagSizeBytes = 16;

    /// <summary>
    /// Derived AES-256 subkey length in bytes.
    /// </summary>
    public const int DerivedKeySizeBytes = 32;

    /// <summary>
    /// Root key store supplying the 256-bit master key material.
    /// </summary>
    private readonly DataProtectionRootKeyStore _keyStore;

    /// <summary>
    /// Initializes a new instance of the <see cref="Aes256GcmXmlEncryptor"/> class.
    /// </summary>
    /// <param name="keyStore">The Data Protection root key store.</param>
    public Aes256GcmXmlEncryptor(DataProtectionRootKeyStore keyStore)
    {
        ArgumentNullException.ThrowIfNull(keyStore);
        this._keyStore = keyStore;
    }

    /// <summary>
    /// Gets the HKDF context info and AES-GCM associated authenticated data label.
    /// </summary>
    internal static ReadOnlySpan<byte> DomainContext => "StreamActions.DataProtection.KeyRing.v1"u8;

    /// <inheritdoc />
    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        ArgumentNullException.ThrowIfNull(plaintextElement);

        byte[] rootKey = new byte[DataProtectionRootKeyStore.KeySizeBytes];
        try
        {
            this._keyStore.CopyKeyBytes(rootKey);
            return EncryptElement(plaintextElement, rootKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rootKey);
        }
    }

    /// <summary>
    /// Encrypts <paramref name="plaintextElement"/> using the supplied 256-bit <paramref name="rootKeyBytes"/>.
    /// </summary>
    /// <param name="plaintextElement">The plaintext XML element to encrypt.</param>
    /// <param name="rootKeyBytes">The 32-byte root key material.</param>
    /// <returns>The <see cref="EncryptedXmlInfo"/> describing the encrypted XML payload and decryptor type.</returns>
    internal static EncryptedXmlInfo EncryptElement(XElement plaintextElement, ReadOnlySpan<byte> rootKeyBytes)
    {
        ArgumentNullException.ThrowIfNull(plaintextElement);
        if (rootKeyBytes.Length != DataProtectionRootKeyStore.KeySizeBytes)
        {
            throw new ArgumentException($"Root key must be {DataProtectionRootKeyStore.KeySizeBytes} bytes.", nameof(rootKeyBytes));
        }

        string plaintextXml = plaintextElement.ToString(SaveOptions.DisableFormatting);
        byte[] plaintextBytes = Encoding.UTF8.GetBytes(plaintextXml);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        byte[] derivedKey = new byte[DerivedKeySizeBytes];
        byte[] ciphertext = new byte[plaintextBytes.Length];
        byte[] tag = new byte[TagSizeBytes];

        try
        {
            HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                rootKeyBytes,
                derivedKey,
                salt,
                DomainContext);

            using AesGcm aesGcm = new(derivedKey, TagSizeBytes);
            aesGcm.Encrypt(nonce, plaintextBytes, ciphertext, tag, DomainContext);

            XElement encryptedElement = new(
                "aes256GcmEncryptedKey",
                new XAttribute("version", "1"),
                new XElement("salt", Convert.ToBase64String(salt)),
                new XElement("nonce", Convert.ToBase64String(nonce)),
                new XElement("tag", Convert.ToBase64String(tag)),
                new XElement("ciphertext", Convert.ToBase64String(ciphertext)));

            return new EncryptedXmlInfo(encryptedElement, typeof(Aes256GcmXmlDecryptor));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derivedKey);
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }
}
