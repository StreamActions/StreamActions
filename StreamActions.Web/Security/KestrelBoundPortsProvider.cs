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

using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using StreamActions.Core.Http;

namespace StreamActions.Web.Security;

/// <summary>
/// Resolves TCP ports actively bound by the hosting <see cref="IServer"/> (such as Kestrel)
/// lazily from <see cref="IServerAddressesFeature"/> so outbound HTTP requests cannot target
/// self-hosted loopback endpoints.
/// </summary>
public sealed class KestrelBoundPortsProvider : IHostBoundPortsProvider
{
    /// <summary>
    /// Root service provider used to resolve <see cref="IServer"/> lazily once the host has bound its listeners.
    /// </summary>
    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="KestrelBoundPortsProvider"/> class.
    /// </summary>
    /// <param name="serviceProvider">The application service provider.</param>
    public KestrelBoundPortsProvider(IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        this._serviceProvider = serviceProvider;
    }

    /// <inheritdoc />
    public IReadOnlyCollection<int> GetBoundPorts()
    {
        IServer? server = this._serviceProvider.GetService<IServer>();
        IServerAddressesFeature? addressesFeature = server?.Features.Get<IServerAddressesFeature>();
        if (addressesFeature is null || addressesFeature.Addresses.Count == 0)
        {
            return [];
        }

        HashSet<int> ports = [];
        foreach (string address in addressesFeature.Addresses)
        {
            if (TryExtractPort(address, out int port))
            {
                _ = ports.Add(port);
            }
        }

        if (ports.Count == 0)
        {
            return [];
        }

        int[] sorted = [.. ports];
        Array.Sort(sorted);
        return sorted;
    }

    /// <summary>
    /// Attempts to extract a valid TCP port number from an ASP.NET Core server binding address.
    /// </summary>
    /// <param name="address">The server binding address string.</param>
    /// <param name="port">When this method returns <see langword="true"/>, contains the extracted TCP port.</param>
    /// <returns><see langword="true"/> if a valid TCP port in range <c>1..65535</c> was extracted; otherwise, <see langword="false"/>.</returns>
    private static bool TryExtractPort(string? address, out int port)
    {
        port = 0;
        if (string.IsNullOrWhiteSpace(address))
        {
            return false;
        }

        string trimmed = address.Trim();
        try
        {
            BindingAddress binding = BindingAddress.Parse(trimmed);
            if (!binding.IsUnixPipe && !binding.IsNamedPipe && binding.Port is >= 1 and <= 65535)
            {
                port = binding.Port;
                return true;
            }
        }
        catch (FormatException)
        {
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsed) && parsed.Port is >= 1 and <= 65535)
            {
                port = parsed.Port;
                return true;
            }
        }

        return false;
    }
}
