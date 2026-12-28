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
using StreamActions.Integrations.Tips.Kofi;

namespace StreamActions.Integrations.Tests.Tips;

public sealed class KofiWebhookParserTests
{
    #region DocParserAttribute

    [Fact]
    [Trait("Member", "DocParserAttribute")]
    public void KofiWebhookParser_IsDecoratedWithExpectedDocParserAttribute()
    {
        object[] attributes = typeof(KofiWebhookParser).GetCustomAttributes(typeof(DocParserAttribute), inherit: false);

        DocParserAttribute attribute = attributes.Should().ContainSingle().Which.Should().BeOfType<DocParserAttribute>().Subject;
        _ = attribute.FriendlyName.Should().Be("Ko-fi Webhooks");
        _ = attribute.IssueId.Should().Be(289);
        _ = attribute.Uri.Should().Be("https://help.ko-fi.com/hc/en-us/articles/360004162298-Does-Ko-fi-have-an-API-or-webhook");
        _ = attribute.Parser.Should().Be("kofi/KofiParser");
    }

    #endregion DocParserAttribute

    #region ParseAndVerify

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WithValidShopOrderFormBody_DecodesFieldsAndBuildsCompositeDedupKey()
    {
        const string json = """
            {
              "verification_token": "tok-secret-123",
              "message_id": "msg-abc-1",
              "timestamp": "2026-10-05T14:30:00Z",
              "type": "Shop Order",
              "is_public": true,
              "from_name": "Jordan Example",
              "message": "Love the stream!",
              "amount": "24.50",
              "url": "https://ko-fi.com/Home/CoffeeShop?txid=tx-xyz-9",
              "currency": "USD",
              "is_subscription_payment": false,
              "is_first_subscription_payment": false,
              "shop_items": [
                {
                  "direct_link_code": "1a2b3c",
                  "variation_name": "Blue Hoodie XL",
                  "quantity": 2
                }
              ],
              "kofi_transaction_id": "tx-xyz-9"
            }
            """;
        string formBody = $"data={Uri.EscapeDataString(json)}";

        KofiWebhookParseResult result = KofiWebhookParser.ParseAndVerify(formBody, "tok-secret-123");

        _ = result.IsValid.Should().BeTrue();
        _ = result.Status.Should().Be(KofiWebhookParseResult.KofiWebhookParseStatuses.Success);
        _ = result.CompositeDedupKey.Should().Be("msg-abc-1:tx-xyz-9");
        _ = result.Payload.Should().NotBeNull();
        _ = result.Payload!.Type.Should().Be("Shop Order");
        _ = result.Payload.FromName.Should().Be("Jordan Example");
        _ = result.Payload.Amount.Should().Be(24.50m);
        _ = result.Payload.Currency.Should().Be("USD");
        _ = result.Payload.IsPublic.Should().BeTrue();
        _ = result.Payload.Url.Should().Be(new Uri("https://ko-fi.com/Home/CoffeeShop?txid=tx-xyz-9"));
        _ = result.Payload.TimestampUtc.Should().Be(new DateTimeOffset(2026, 10, 5, 14, 30, 0, TimeSpan.Zero));
        KofiShopItem item = result.Payload.ShopItems.Should().ContainSingle().Subject;
        _ = item.DirectLinkCode.Should().Be("1a2b3c");
        _ = item.VariationName.Should().Be("Blue Hoodie XL");
        _ = item.Quantity.Should().Be(2);
    }

    [Theory]
    [InlineData("Donation", false, false, null)]
    [InlineData("Subscription", true, true, "Gold Tier")]
    [InlineData("Commission", false, false, null)]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WithSupportedEventTypes_ParsesSubscriptionAndTierFields(
        string kofiType,
        bool isSubscription,
        bool isFirstSubscription,
        string? tierName)
    {
        string tierJson = tierName is null ? "null" : $"\"{tierName}\"";
        string json = $$"""
            {
              "verification_token": "tok-1",
              "message_id": "m-1",
              "kofi_transaction_id": "t-1",
              "timestamp": "2026-10-05T14:30:00Z",
              "type": "{{kofiType}}",
              "is_public": false,
              "from_name": "Sam",
              "message": "Thanks!",
              "amount": 10.00,
              "currency": "EUR",
              "is_subscription_payment": {{(isSubscription ? "true" : "false")}},
              "is_first_subscription_payment": {{(isFirstSubscription ? "true" : "false")}},
              "tier_name": {{tierJson}}
            }
            """;
        string formBody = $"data={Uri.EscapeDataString(json).Replace("%20", "+", StringComparison.Ordinal)}";

        KofiWebhookParseResult result = KofiWebhookParser.ParseAndVerify(formBody, "tok-1");

        _ = result.IsValid.Should().BeTrue();
        _ = result.Payload!.Type.Should().Be(kofiType);
        _ = result.Payload.IsSubscriptionPayment.Should().Be(isSubscription);
        _ = result.Payload.IsFirstSubscriptionPayment.Should().Be(isFirstSubscription);
        _ = result.Payload.TierName.Should().Be(tierName);
        _ = result.Payload.IsPublic.Should().BeFalse();
        _ = result.Payload.Amount.Should().Be(10.00m);
        _ = result.Payload.Currency.Should().Be("EUR");
    }

    [Fact]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WhenVerificationTokenMismatches_ReturnsInvalidToken()
    {
        const string json = """
            {
              "verification_token": "wrong-token",
              "message_id": "msg-1",
              "kofi_transaction_id": "tx-1",
              "type": "Donation",
              "amount": "5.00"
            }
            """;
        string formBody = $"data={Uri.EscapeDataString(json)}";

        KofiWebhookParseResult result = KofiWebhookParser.ParseAndVerify(formBody, "expected-token");

        _ = result.IsValid.Should().BeFalse();
        _ = result.Status.Should().Be(KofiWebhookParseResult.KofiWebhookParseStatuses.InvalidToken);
    }

    [Theory]
    [InlineData("")]
    [InlineData("other=123")]
    [InlineData("data=")]
    [InlineData("data=%7Bnot-json%7D")]
    [InlineData("data=%5B1%2C2%5D")]
    [Trait("Member", "ParseAndVerify")]
    public void ParseAndVerify_WhenFormBodyOrJsonMalformed_ReturnsMalformedPayload(string formBody)
    {
        KofiWebhookParseResult result = KofiWebhookParser.ParseAndVerify(formBody, "expected-token");

        _ = result.IsValid.Should().BeFalse();
        _ = result.Status.Should().Be(KofiWebhookParseResult.KofiWebhookParseStatuses.MalformedPayload);
    }

    #endregion ParseAndVerify

    #region BuildCompositeDedupKey

    [Theory]
    [InlineData("msg-1", "tx-1", "msg-1:tx-1")]
    [InlineData("msg-1", null, "msg-1")]
    [InlineData(null, "tx-1", "tx-1")]
    [InlineData(" ", " ", null)]
    [Trait("Member", "BuildCompositeDedupKey")]
    public void BuildCompositeDedupKey_WithVariousIdentifierCombinations_ReturnsExpectedKey(
        string? messageId,
        string? transactionId,
        string? expectedKey)
    {
        KofiWebhookPayload payload = new()
        {
            MessageId = messageId,
            KofiTransactionId = transactionId
        };

        string? key = KofiWebhookParser.BuildCompositeDedupKey(payload);

        _ = key.Should().Be(expectedKey);
    }

    #endregion BuildCompositeDedupKey
}
