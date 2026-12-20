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

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using StreamActions.Core.Configuration;
using StreamActions.Core.Security;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography.X509Certificates;

namespace StreamActions.Daemon.Security;

/// <summary>
/// Records the resolved file-system directory storing persisted ASP.NET Core Data Protection key-ring XML files.
/// </summary>
/// <param name="KeyRingDirectory">The full directory path containing <c>key-*.xml</c> files.</param>
internal sealed record DataProtectionKeyRingLocation(string KeyRingDirectory);

/// <summary>
/// Configures ASP.NET Core Data Protection key-ring persistence, key-ring encryption, and cryptographic posture metadata.
/// </summary>
internal static class DataProtectionKeyRingConfigurator
{
    /// <summary>
    /// Default file name for the auto-generated portable AES-256-GCM root key.
    /// </summary>
    public const string DefaultRootKeyFileName = "dataprotection-root.key";

    /// <summary>
    /// Default file name for the Windows DPAPI-wrapped Data Protection root key.
    /// </summary>
    public const string DefaultDpapiRootKeyFileName = "dataprotection-root.dpapi";

    /// <summary>
    /// ASP.NET Core Data Protection <see cref="AppContext"/> switch that forces synchronous key-ring refreshes
    /// instead of scheduling unawaited background <see cref="Task"/> refreshes that can outlive
    /// <see cref="IServiceProvider"/> and <see cref="DataProtectionRootKeyStore"/> disposal.
    /// </summary>
    private const string _disableAsyncKeyRingUpdateSwitch =
        "Microsoft.AspNetCore.DataProtection.KeyManagement.DisableAsyncKeyRingUpdate";

    /// <summary>
    /// Configures Data Protection key persistence and key-ring protection for the host.
    /// </summary>
    /// <param name="services">The host service collection.</param>
    /// <param name="bootstrap">The resolved host bootstrap options.</param>
    /// <returns>The configured <see cref="CryptoPostureOptions"/> instance.</returns>
    public static CryptoPostureOptions Configure(IServiceCollection services, BootstrapOptions bootstrap)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(bootstrap);

        string keyRingDir = ResolveKeyRingDirectory(bootstrap);
        _ = Directory.CreateDirectory(keyRingDir);

        IDataProtectionBuilder dataProtection = services.AddDataProtection()
            .SetApplicationName("StreamActions")
            .PersistKeysToFileSystem(new DirectoryInfo(keyRingDir));

        return Configure(dataProtection, services, bootstrap);
    }

    /// <summary>
    /// Configures key-ring protection and cryptographic posture options on an existing <see cref="IDataProtectionBuilder"/>.
    /// </summary>
    /// <param name="dataProtection">The Data Protection builder to configure.</param>
    /// <param name="services">The host service collection.</param>
    /// <param name="bootstrap">The resolved host bootstrap options.</param>
    /// <returns>The configured <see cref="CryptoPostureOptions"/> instance.</returns>
    public static CryptoPostureOptions Configure(
        IDataProtectionBuilder dataProtection,
        IServiceCollection services,
        BootstrapOptions bootstrap)
    {
        ArgumentNullException.ThrowIfNull(dataProtection);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(bootstrap);

        AppContext.SetSwitch(_disableAsyncKeyRingUpdateSwitch, isEnabled: true);

        string keyRingDir = ResolveKeyRingDirectory(bootstrap);
        _ = services.Replace(ServiceDescriptor.Singleton(new DataProtectionKeyRingLocation(keyRingDir)));

        CryptoPostureOptions postureOptions = ResolveOrCreatePostureOptions(services);

        if (!string.IsNullOrWhiteSpace(bootstrap.DataProtection.RootKeyPath))
        {
            ConfigureRootKeyStore(
                dataProtection,
                services,
                postureOptions,
                bootstrap.DataProtection.RootKeyPath,
                isDpapiProtected: false,
                DataProtectionKeyProtectionMode.Aes256GcmRootKey);
        }
        else if (bootstrap.DataProtection.UseWindowsDpapi)
        {
            if (OperatingSystem.IsWindows())
            {
                string dpapiRootKeyPath = Path.Combine(bootstrap.Paths.ConfigDir, DefaultDpapiRootKeyFileName);
                ConfigureRootKeyStore(
                    dataProtection,
                    services,
                    postureOptions,
                    dpapiRootKeyPath,
                    isDpapiProtected: true,
                    DataProtectionKeyProtectionMode.WindowsDpapi);
                postureOptions.AdditionalWarnings.Add(
                    "Windows DPAPI wraps the Data Protection root key for this machine and user account; back up a passphrase-protected .sarootkey recovery file for machine migration or disaster recovery.");
            }
            else
            {
                postureOptions.AdditionalWarnings.Add(
                    "Bootstrap:DataProtection:UseWindowsDpapi is enabled on a non-Windows host and was ignored; using the default portable AES-256-GCM root key instead.");
                string defaultRootKeyPath = Path.Combine(bootstrap.Paths.ConfigDir, DefaultRootKeyFileName);
                ConfigureRootKeyStore(
                    dataProtection,
                    services,
                    postureOptions,
                    defaultRootKeyPath,
                    isDpapiProtected: false,
                    DataProtectionKeyProtectionMode.Aes256GcmRootKey);
            }
        }
        else if (!string.IsNullOrWhiteSpace(bootstrap.DataProtection.CertificatePath))
        {
            ConfigureLegacyX509Certificate(
                dataProtection,
                postureOptions,
                bootstrap.DataProtection.CertificatePath,
                bootstrap.DataProtection.CertificatePassword);
        }
        else
        {
            string defaultRootKeyPath = Path.Combine(bootstrap.Paths.ConfigDir, DefaultRootKeyFileName);
            ConfigureRootKeyStore(
                dataProtection,
                services,
                postureOptions,
                defaultRootKeyPath,
                isDpapiProtected: false,
                DataProtectionKeyProtectionMode.Aes256GcmRootKey);
        }

        return postureOptions;
    }

    /// <summary>
    /// Resolves the normalized Data Protection key-ring directory path from <paramref name="bootstrap"/>.
    /// </summary>
    /// <param name="bootstrap">The host bootstrap options.</param>
    /// <returns>The resolved full directory path.</returns>
    private static string ResolveKeyRingDirectory(BootstrapOptions bootstrap)
    {
        string rawPath = string.IsNullOrWhiteSpace(bootstrap.DataProtection.KeyRingDir)
            ? Path.Combine(bootstrap.Paths.DataDir, "keys")
            : bootstrap.DataProtection.KeyRingDir;
        return Path.GetFullPath(rawPath.Trim());
    }

    /// <summary>
    /// Registers <see cref="DataProtectionRootKeyStore"/>, configures <see cref="Aes256GcmXmlEncryptor"/> on the key ring,
    /// and binds the live root key fingerprint provider on <paramref name="postureOptions"/>.
    /// </summary>
    /// <param name="dataProtection">The Data Protection builder.</param>
    /// <param name="services">The host service collection.</param>
    /// <param name="postureOptions">The cryptographic posture options to update.</param>
    /// <param name="rootKeyPath">The root key file path.</param>
    /// <param name="isDpapiProtected">Whether the root key file is wrapped with Windows DPAPI.</param>
    /// <param name="protectionMode">The resulting <see cref="DataProtectionKeyProtectionMode"/>.</param>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Registered in DI via factory lambda so ServiceProvider owns and disposes the singleton DataProtectionRootKeyStore.")]
    private static void ConfigureRootKeyStore(
        IDataProtectionBuilder dataProtection,
        IServiceCollection services,
        CryptoPostureOptions postureOptions,
        string rootKeyPath,
        bool isDpapiProtected,
        DataProtectionKeyProtectionMode protectionMode)
    {
        DataProtectionRootKeyStore keyStore = new(rootKeyPath, isDpapiProtected, NullLoggerFactory.Instance);
        _ = services.Replace(ServiceDescriptor.Singleton(_ => keyStore));

        _ = dataProtection.Services.AddOptions<KeyManagementOptions>()
            .Configure<DataProtectionRootKeyStore>(static (options, store) =>
                options.XmlEncryptor = new Aes256GcmXmlEncryptor(store));

        postureOptions.KeyRingProtectionMode = protectionMode;
        postureOptions.RootKeyFingerprintProvider = keyStore.GetRootKeyFingerprint;
    }

    /// <summary>
    /// Configures legacy X.509 certificate wrapping on the key ring and records a NIST IR 8547 deprecation warning.
    /// </summary>
    /// <param name="dataProtection">The Data Protection builder.</param>
    /// <param name="postureOptions">The cryptographic posture options to update.</param>
    /// <param name="certificatePath">The X.509 certificate file path.</param>
    /// <param name="certificatePassword">The optional certificate password.</param>
    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "ASP.NET Core Data Protection retains the X509Certificate2 instance for the lifetime of the host.")]
    private static void ConfigureLegacyX509Certificate(
        IDataProtectionBuilder dataProtection,
        CryptoPostureOptions postureOptions,
        string certificatePath,
        string? certificatePassword)
    {
        X509Certificate2 certificate = LoadCertificate(certificatePath, certificatePassword);
        _ = dataProtection.ProtectKeysWithCertificate(certificate);

        postureOptions.KeyRingProtectionMode = DataProtectionKeyProtectionMode.LegacyX509Certificate;
        postureOptions.RootKeyFingerprintProvider = null;
        postureOptions.AdditionalWarnings.Add(
            "Bootstrap:DataProtection:CertificatePath is configured; X.509 certificate key wrapping uses classical RSA EncryptedXml and is deprecated under NIST IR 8547.");
    }

    /// <summary>
    /// Loads a PKCS#12 or PEM X.509 certificate from disk.
    /// </summary>
    /// <param name="certificatePath">The certificate file path.</param>
    /// <param name="password">The optional certificate password.</param>
    /// <returns>The loaded <see cref="X509Certificate2"/> instance.</returns>
    private static X509Certificate2 LoadCertificate(string certificatePath, string? password)
    {
        string fullPath = Path.GetFullPath(certificatePath.Trim());
        string extension = Path.GetExtension(fullPath);

        return string.Equals(extension, ".pem", StringComparison.OrdinalIgnoreCase)
            ? string.IsNullOrEmpty(password)
                ? X509Certificate2.CreateFromPemFile(fullPath)
                : X509Certificate2.CreateFromEncryptedPemFile(fullPath, password)
            : X509CertificateLoader.LoadPkcs12FromFile(fullPath, password);
    }

    /// <summary>
    /// Resolves an existing singleton <see cref="CryptoPostureOptions"/> instance from <paramref name="services"/> or registers a new one.
    /// </summary>
    /// <param name="services">The host service collection.</param>
    /// <returns>The active <see cref="CryptoPostureOptions"/> singleton instance.</returns>
    private static CryptoPostureOptions ResolveOrCreatePostureOptions(IServiceCollection services)
    {
        ServiceDescriptor? existing = services.FirstOrDefault(static d => d.ServiceType == typeof(CryptoPostureOptions));
        if (existing?.ImplementationInstance is CryptoPostureOptions existingInstance)
        {
            return existingInstance;
        }

        CryptoPostureOptions options = new();
        _ = services.Replace(ServiceDescriptor.Singleton(options));
        return options;
    }
}
