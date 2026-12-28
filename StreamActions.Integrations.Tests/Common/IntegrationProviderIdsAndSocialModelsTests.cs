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

namespace StreamActions.Integrations.Tests.Common;

public sealed class IntegrationProviderIdsAndSocialModelsTests
{
    #region IntegrationProviderIds

    [Fact]
    [Trait("Member", "All")]
    public void IntegrationProviderIds_All_ContainsAllFifteenUniqueCanonicalIds()
    {
        string[] expected =
        [
            "streamlabs",
            "streamelements",
            "kofi",
            "tipeeestream",
            "patreon",
            "buymeacoffee",
            "fourthwall",
            "throne",
            "tiltify",
            "donordrive",
            "justgiving",
            "streamlabs_charity",
            "mastodon",
            "bluesky",
            "threads"
        ];

        _ = IntegrationProviderIds.All.Should().HaveCount(15)
            .And.OnlyHaveUniqueItems()
            .And.Equal(expected);
    }

    [Fact]
    [Trait("Member", "IntegrationArea")]
    public void IntegrationArea_ContainsExpectedValues() =>
        _ = Enum.GetNames<IntegrationArea>().Should().Equal("Tips", "Charity", "Social");

    #endregion

    #region SocialModels

    [Fact]
    [Trait("Member", "SocialModels")]
    public void SocialEnums_ContainExpectedValues()
    {
        _ = Enum.GetNames<SocialPollType>().Should().Equal("Posts", "Mentions", "Reposts");
        _ = Enum.GetNames<SocialItemType>().Should().Equal("Post", "Repost", "Mention", "Reply", "Quote");
    }

    [Fact]
    [Trait("Member", "SocialModels")]
    public void SocialRecords_PreserveInitializedProperties()
    {
        SocialLinkCard linkCard = new()
        {
            Url = new("https://example.com/post"),
            Title = "Live now",
            Description = "Streaming session",
            ThumbnailUrl = new("https://example.com/thumb.png")
        };

        SocialItem item = new()
        {
            Id = "post-1",
            ProviderId = IntegrationProviderIds.Bluesky,
            ItemType = SocialItemType.Post,
            AuthorId = "did:plc:123",
            AuthorHandle = "streamer.bsky.social",
            AuthorDisplayName = "Streamer",
            Text = "Going live!",
            Url = new("https://bsky.app/profile/streamer.bsky.social/post/1"),
            PublishedAt = new DateTimeOffset(2025, 1, 1, 12, 0, 0, TimeSpan.Zero),
            ParentItemId = null,
            LinkCard = linkCard,
            MediaUrls = [new("https://example.com/media.png")]
        };

        SocialFetchResult fetchResult = new()
        {
            Items = [item],
            NextCursor = "cursor-2",
            Succeeded = true
        };

        SocialPostResult postResult = new()
        {
            Succeeded = true,
            PostId = "post-1",
            PostUrl = item.Url
        };

        _ = fetchResult.Succeeded.Should().BeTrue();
        _ = fetchResult.NextCursor.Should().Be("cursor-2");
        _ = fetchResult.Items.Should().ContainSingle().Which.LinkCard.Should().Be(linkCard);
        _ = postResult.Succeeded.Should().BeTrue();
        _ = postResult.PostId.Should().Be("post-1");
        _ = postResult.PostUrl.Should().Be(item.Url);
    }

    #endregion
}
