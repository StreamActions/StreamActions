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

using Deque.AxeCore.Commons;
using StreamActions.Web.E2E.Tests.Infrastructure;

namespace StreamActions.Web.E2E.Tests;

/// <summary>
/// Unit tests for <see cref="ResponsiveUiAssertions"/>.
/// </summary>
public sealed class ResponsiveUiAssertionsTests
{
    #region CreateWcag22AaRunOptions

    /// <summary>
    /// Verifies that <see cref="ResponsiveUiAssertions.CreateWcag22AaRunOptions"/> configures all WCAG 2.0, 2.1, and 2.2 Level A and AA tags
    /// and leaves nested iframe traversal at AxeCore's default when <c>includeIframes</c> is <see langword="true"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateWcag22AaRunOptions")]
    public void CreateWcag22AaRunOptionsWhenIncludeIframesIsTrueRetainsWcag22AaTagsAndDefaultIframeTraversal()
    {
        AxeRunOptions options = ResponsiveUiAssertions.CreateWcag22AaRunOptions(includeIframes: true);

        _ = options.Iframes.Should().BeNull();
        _ = options.RunOnly.Should().NotBeNull();
        _ = options.RunOnly.Type.Should().Be("tag");
        _ = options.RunOnly.Values.Should().Equal("wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa");
    }

    /// <summary>
    /// Verifies that <see cref="ResponsiveUiAssertions.CreateWcag22AaRunOptions"/> sets <see cref="AxeRunOptions.Iframes"/> to <see langword="false"/>
    /// while preserving all WCAG 2.2 Level AA tags when <c>includeIframes</c> is <see langword="false"/>.
    /// </summary>
    [Fact]
    [Trait("Member", "CreateWcag22AaRunOptions")]
    public void CreateWcag22AaRunOptionsWhenIncludeIframesIsFalseDisablesNestedIframeTraversalWhilePreservingWcag22AaTags()
    {
        AxeRunOptions options = ResponsiveUiAssertions.CreateWcag22AaRunOptions(includeIframes: false);

        _ = options.Iframes.Should().BeFalse();
        _ = options.RunOnly.Should().NotBeNull();
        _ = options.RunOnly.Type.Should().Be("tag");
        _ = options.RunOnly.Values.Should().Equal("wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa");
    }

    #endregion
}
