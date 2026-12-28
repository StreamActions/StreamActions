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

using StreamActions.Common.Attributes;
using StreamActions.Integrations.Tips.Streamlabs;
using System.Reflection;

namespace StreamActions.Integrations.Tests.Common;

/// <summary>
/// Assembly-wide verification tests for <see cref="DocParserAttribute"/> declarations in <c>StreamActions.Integrations</c>.
/// </summary>
public sealed class DocParserAttributeTests
{
    #region DocParserAttribute

    /// <summary>
    /// Verifies that every <see cref="DocParserAttribute"/> in <c>StreamActions.Integrations</c> has a unique URI and friendly name.
    /// </summary>
    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void IntegrationsAssembly_DocParserAttributes_HaveUniqueUrisAndFriendlyNames()
    {
        DocParserAttribute[] attributes = [.. typeof(StreamlabsClient).Assembly
            .GetTypes()
            .SelectMany(static type => type.GetCustomAttributes<DocParserAttribute>(inherit: false))];

        _ = attributes.Should().NotBeEmpty();
        _ = attributes.Should().OnlyHaveUniqueItems(static attribute => attribute.Uri);
        _ = attributes.Should().OnlyHaveUniqueItems(static attribute => attribute.FriendlyName);
    }

    #endregion DocParserAttribute
}
