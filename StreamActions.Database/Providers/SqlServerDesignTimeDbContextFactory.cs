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

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace StreamActions.Database.Providers;

/// <summary>
/// Offline design-time factory for <see cref="SqlServerStreamActionsDbContext"/> used by EF Core migration tooling.
/// </summary>
public sealed class SqlServerDesignTimeDbContextFactory : IDesignTimeDbContextFactory<SqlServerStreamActionsDbContext>
{
    /// <summary>
    /// Creates a new <see cref="SqlServerStreamActionsDbContext"/> configured identically to runtime defaults.
    /// </summary>
    /// <param name="args">Arguments provided by the design-time tool.</param>
    /// <returns>A configured <see cref="SqlServerStreamActionsDbContext"/> instance.</returns>
    public SqlServerStreamActionsDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<SqlServerStreamActionsDbContext> optionsBuilder = new();
        _ = StreamActionsDbContext.ConfigureDefaultOptions(optionsBuilder)
            .UseSqlServer("Server=localhost;Database=streamactions_design;Integrated Security=True;TrustServerCertificate=True");
        return new SqlServerStreamActionsDbContext(optionsBuilder.Options);
    }
}
