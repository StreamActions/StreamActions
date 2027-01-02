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

using FluentAssertions;
using StreamActions.Abstractions.Overlays;
using StreamActions.Integrations.UI.Services;
using StreamActions.Integrations.UI.Tests.TestDoubles;
using Xunit;
using XunitTestContext = Xunit.TestContext;

namespace StreamActions.Integrations.UI.Tests.Services;

/// <summary>
/// Unit tests for <see cref="IntegrationOverlayCupHelper"/> token visual validation.
/// </summary>
public sealed class IntegrationOverlayCupHelperTests
{
    #region DropSafeTokensAsync

    /// <summary>
    /// Verifies that valid local Media VFS asset IDs and curated symbolic provider icon keys are forwarded to <see cref="IOverlayCupService.DropTokensAsync"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "DropSafeTokensAsync")]
    public async Task DropSafeTokensAsync_WhenTokensUseLocalMediaAssetOrCuratedIconKey_ForwardsToCupService()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        RecordingOverlayCupService cupService = new();
        IntegrationOverlayCupHelper helper = new(cupService);
        CupDropRequest request = new(
            Guid.NewGuid(),
            "tips-cup",
            [
                new CupTokenVisual(MediaAssetId: Guid.NewGuid(), Label: "Custom Gem"),
                new CupTokenVisual(ProviderIconKey: "kofi:tip:badge", Label: "Ko-fi Badge"),
                new CupTokenVisual(ProviderIconKey: "integrations.tiltify_heart-1", Label: "Tiltify Heart"),
            ]);

        CupDropResult result = await helper.DropSafeTokensAsync(request, ct);

        _ = result.Accepted.Should().BeTrue();
        _ = result.DroppedCount.Should().Be(3);
        _ = cupService.DropRequests.Should().ContainSingle().Which.Should().Be(request);
    }

    /// <summary>
    /// Verifies that external URLs and unsafe URI schemes are rejected without invoking <see cref="IOverlayCupService.DropTokensAsync"/>.
    /// </summary>
    /// <param name="unsafeKey">The untrusted provider icon key candidate.</param>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Theory]
    [InlineData("https://example.com/icon.png")]
    [InlineData("http://example.com/icon.png")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:image/svg+xml,<svg/>")]
    [InlineData("//cdn.example.com/icon.png")]
    [InlineData("vbscript:msgbox(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("blob:https://example.com/abc")]
    [InlineData("ftp://example.com/icon.png")]
    [Trait("Member", "DropSafeTokensAsync")]
    public async Task DropSafeTokensAsync_WhenProviderIconKeyIsExternalOrUnsafe_RejectsWithoutCallingCupService(string unsafeKey)
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        RecordingOverlayCupService cupService = new();
        IntegrationOverlayCupHelper helper = new(cupService);
        CupDropRequest request = new(
            Guid.NewGuid(),
            "tips-cup",
            [new CupTokenVisual(ProviderIconKey: unsafeKey)]);

        CupDropResult result = await helper.DropSafeTokensAsync(request, ct);

        _ = result.Accepted.Should().BeFalse();
        _ = result.DroppedCount.Should().Be(0);
        _ = result.RejectionReason.Should().NotBeNullOrWhiteSpace();
        _ = cupService.DropRequests.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that empty token lists, null token entries, tokens missing both visual sources,
    /// and a missing <see cref="IOverlayCupService"/> all return rejected results.
    /// </summary>
    /// <returns>A task representing the asynchronous test execution.</returns>
    [Fact]
    [Trait("Member", "DropSafeTokensAsync")]
    public async Task DropSafeTokensAsync_WhenRequestIncompleteOrServiceMissing_ReturnsRejectedResult()
    {
        CancellationToken ct = XunitTestContext.Current.CancellationToken;
        Guid workspaceId = Guid.NewGuid();
        RecordingOverlayCupService cupService = new();
        IntegrationOverlayCupHelper helper = new(cupService);

        CupDropResult emptyTokens = await helper.DropSafeTokensAsync(new CupDropRequest(workspaceId, "cup", []), ct);
        CupDropResult nullToken = await helper.DropSafeTokensAsync(new CupDropRequest(workspaceId, "cup", [null!]), ct);
        CupDropResult missingSource = await helper.DropSafeTokensAsync(new CupDropRequest(workspaceId, "cup", [new CupTokenVisual(Label: "Empty")]), ct);
        CupDropResult missingService = await new IntegrationOverlayCupHelper(cupService: null)
            .DropSafeTokensAsync(new CupDropRequest(workspaceId, "cup", [new CupTokenVisual(ProviderIconKey: "kofi:coin")]), ct);

        _ = emptyTokens.Accepted.Should().BeFalse();
        _ = nullToken.Accepted.Should().BeFalse();
        _ = missingSource.Accepted.Should().BeFalse();
        _ = missingService.Accepted.Should().BeFalse();
        _ = cupService.DropRequests.Should().BeEmpty();
    }

    #endregion DropSafeTokensAsync
}
