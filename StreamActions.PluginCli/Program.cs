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

namespace StreamActions.PluginCli;

/// <summary>
/// Process entrypoint for the <c>streamactions-plugin</c> packaging and signing CLI tool.
/// </summary>
internal static class Program
{
    /// <summary>
    /// Executes the CLI with process arguments and standard I/O streams.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>The process exit code (<c>0</c> on success, non-zero on error).</returns>
    public static async Task<int> Main(string[] args) =>
        await PluginCliApplication.RunAsync(args, Console.Out, Console.Error).ConfigureAwait(false);
}
