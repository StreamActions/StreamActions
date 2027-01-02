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

using Doka.EntityFrameworkCore.MySql;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace StreamActions.Database.Providers;

/// <summary>
/// Offline design-time factory for <see cref="MySqlStreamActionsDbContext"/> used by EF Core migration tooling.
/// </summary>
public sealed class MySqlDesignTimeDbContextFactory : IDesignTimeDbContextFactory<MySqlStreamActionsDbContext>
{
    /// <summary>
    /// Creates a new <see cref="MySqlStreamActionsDbContext"/> configured identically to runtime defaults using an explicit offline server version compatible with MySQL 8.4 and MariaDB 11.8.
    /// </summary>
    /// <param name="args">Arguments provided by the design-time tool.</param>
    /// <returns>A configured <see cref="MySqlStreamActionsDbContext"/> instance.</returns>
    public MySqlStreamActionsDbContext CreateDbContext(string[] args)
    {
        DbContextOptionsBuilder<MySqlStreamActionsDbContext> optionsBuilder = new();
        _ = StreamActionsDbContext.ConfigureDefaultOptions(optionsBuilder)
            .UseMySql(
                "Server=localhost;Database=streamactions_design;Uid=streamactions",
                MySqlServerVersion.MySql(new Version(8, 4, 0)));
        return new MySqlStreamActionsDbContext(optionsBuilder.Options);
    }
}
