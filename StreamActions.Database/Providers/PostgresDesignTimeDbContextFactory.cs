/*
 * This file is part of StreamActions.
 * Copyright © 2019-2027 StreamActions Team (streamactions.github.io)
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

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace StreamActions.Database.Providers;

/// <summary>
/// Offline design-time factory for <see cref="PostgresStreamActionsDbContext"/> used by EF Core migration tooling.
/// </summary>
public sealed class PostgresDesignTimeDbContextFactory : IDesignTimeDbContextFactory<PostgresStreamActionsDbContext>
{
    /// <summary>
    /// Creates a new <see cref="PostgresStreamActionsDbContext"/> configured identically to runtime defaults.
    /// </summary>
    /// <param name="args">Arguments provided by the design-time tool.</param>
    /// <returns>A configured <see cref="PostgresStreamActionsDbContext"/> instance.</returns>
    public PostgresStreamActionsDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<PostgresStreamActionsDbContext> optionsBuilder = new();
        _ = StreamActionsDbContext.ConfigureDefaultOptions(optionsBuilder)
            .UseNpgsql("Host=localhost;Database=streamactions_design;Username=streamactions");
        return new PostgresStreamActionsDbContext(optionsBuilder.Options);
    }
}
