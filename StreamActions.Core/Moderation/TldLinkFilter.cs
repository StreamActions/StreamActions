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

using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace StreamActions.Core.Moderation;

/// <summary>
/// Represents a detected URL or domain match produced by <see cref="TldLinkFilter"/>.
/// </summary>
/// <param name="MatchedText">The matched URL or domain substring from the evaluated message.</param>
/// <param name="Host">The normalized host extracted from the match.</param>
/// <param name="IsObfuscated"><see langword="true"/> if the match used anti-workaround dot or TLD obfuscation; otherwise, <see langword="false"/>.</param>
/// <param name="Index">The zero-based start index of the match within the normalized text.</param>
public sealed record LinkFilterMatch(
    string MatchedText,
    string Host,
    bool IsObfuscated,
    int Index);

/// <summary>
/// Linear-time (<see cref="RegexOptions.NonBacktracking"/>) URL, scheme-less IANA TLD domain, and anti-workaround obfuscated link detector with <c>AllowedDomains</c> evaluation.
/// </summary>
public sealed partial class TldLinkFilter
{
    /// <summary>
    /// Built-in comprehensive IANA TLD trie regex pattern generated from the IANA root zone database.
    /// </summary>
    public const string DefaultIanaTldPattern =
        @"(?<tld>(?:a(?:a(?:a|rp)|b(?:b(?:|ott|vie)|c|arth|le|ogado|udhabi)|c(?:|c(?:enture|ountant(?:|s))|o|ademy|tor)|d(?:|s|ult)|e(?:|g|ro|tna)|f(?:|l|rica)|g(?:|akhan|ency)|i(?:|g|r(?:bus|force|tel))|l(?:|i(?:baba|pay)|l(?:y|finanz|state)|s(?:ace|tom)|faromeo)|m(?:|e(?:x|rican(?:express|family))|azon|fam|ica|sterdam)|n(?:z|alytics|droid|quan)|o(?:|l)|p(?:p(?:|le)|artments)|q(?:|uarelle)|r(?:|a(?:b|mco)|t(?:|e)|chi|my|pa)|s(?:|da|ia|sociates)|t(?:|hleta|torney)|u(?:|t(?:o(?:|s)|hor)|ction|di(?:|o|ble)|spost)|w(?:|s)|x(?:|a)|z(?:|ure)|kdn|vianca)|b(?:a(?:|n(?:a(?:mex|narepublic)|[dk])|r(?:|c(?:elona|lay(?:s|card))|efoot|gains)|s(?:eball|ketball)|by|idu|uhaus|yern)|b(?:|[ct]|va)|c(?:[gn])|[dfgjstvwy]|e(?:|a(?:ts|uty)|t|er|ntley|rlin|st(?:|buy))|h(?:|arti)|i(?:|[doz]|ble|ke|ng(?:|o))|l(?:o(?:g|ckbuster|omberg)|ack(?:|friday)|ue)|m(?:|[sw])|n(?:|pparibas)|o(?:|[mtx]|o(?:|k(?:|ing))|s(?:t(?:ik|on)|ch)|ats|ehringer|fa|nd|utique)|r(?:|o(?:adway|ker|ther)|adesco|idgestone|ussels)|u(?:y|ild(?:|ers)|siness|zz)|z(?:|h))|c(?:a(?:|b|l(?:|l|vinklein)|m(?:|p|era)|p(?:etown|ital(?:|one))|r(?:|e(?:|er(?:|s))|s|avan|ds)|s(?:[aeh]|ino)|t(?:|ering|holic)|fe|non)|b(?:[ans]|re)|[cdgkmnv-xz]|e(?:o|nter|rn)|f(?:|[ad])|h(?:|a(?:n(?:el|nel)|t|rity|se)|r(?:istmas|ome)|eap|intai|urch)|i(?:|t(?:i(?:|c)|y(?:|eats)|adel)|priani|rcle|sco)|l(?:|i(?:ck|ni(?:c|que))|o(?:thing|ud)|aims|eaning|ub(?:|med))|o(?:|l(?:lege|ogne)|m(?:|m(?:bank|unity)|p(?:a(?:ny|re)|uter)|cast|sec)|n(?:s(?:truction|ulting)|t(?:act|ractors)|dos)|o(?:[lp]|king(?:|channel))|u(?:ntry|pon(?:|s)|rses)|ach|des|ffee|rsica)|r(?:|s|edit(?:|card|union)|icket|own|uise(?:|s))|u(?:|isinella)|y(?:|mru|ou)|pa)|d(?:a(?:[dy]|t(?:[ae]|ing|sun)|bur|nce)|e(?:|l(?:l|ivery|oitte|ta)|v|al(?:|s|er)|gree|mocrat|nt(?:al|ist)|si(?:|gn))|i(?:s(?:h|co(?:unt|ver))|y|amonds|et|gital|rect(?:|ory))|[jkmz]|o(?:|c(?:s|tor)|[gt]|mains|wnload)|u(?:bai|nlop|pont|rban)|v(?:r|ag)|clk|ds|hl|np|rive|tv)|e(?:a(?:t|rth)|c(?:|o)|d(?:u(?:|cation)|eka)|[eg]|m(?:ail|erck)|n(?:ergy|gineer(?:|ing)|terprises)|r(?:|icsson|ni)|s(?:|q|tate)|t(?:|isalat)|u(?:|s|rovision)|x(?:p(?:ert|osed|ress)|change|traspace)|pson|quipment|vents)|f(?:a(?:i(?:l|rwinds|th)|n(?:|s)|s(?:t|hion)|ge|mily|rm(?:|ers))|e(?:dex|edback|rr(?:ari|ero))|i(?:|d(?:o|elity)|r(?:e(?:|stone)|mdale)|t(?:|ness)|at|lm|na(?:l|nc(?:e|ial))|sh(?:|ing))|[jkm]|l(?:i(?:r|ckr|ghts)|o(?:rist|wers)|y)|o(?:|o(?:|d(?:|network)|tball)|r(?:d|ex|sale|um)|x|undation)|r(?:|e(?:e|senius)|l|o(?:gans|nt(?:door|ier)))|u(?:n(?:|d)|jitsu|rniture|tbol)|tr|yi)|g(?:a(?:|l(?:|l(?:o|ery|up))|[py]|me(?:|s)|rden)|b(?:|iz)|d(?:|n)|e(?:|a|nt(?:|ing)|orge)|[fhnpqstwy]|g(?:|ee)|i(?:|v(?:es|ing)|ft(?:|s))|l(?:|e|ass|ob(?:o|al))|m(?:|[ox]|ail|bh)|o(?:l(?:d(?:|point)|f)|o(?:|g(?:|le)|dyear)|[ptv]|daddy)|r(?:|a(?:inger|phics|tis)|o(?:cery|up)|een|ipe)|u(?:|i(?:de|tars)|ardian|cci|ge|ru))|h(?:a(?:ir|mburg|ngout|us)|e(?:l(?:p|sinki)|r(?:e|mes)|alth(?:|care))|i(?:v|phop|samitsu|tachi)|k(?:|t)|[mnrt]|o(?:l(?:dings|iday)|s(?:t(?:|ing)|pital)|t(?:|el(?:s|es)|mail)|w|ckey|me(?:s(?:|ense)|depot|goods)|nda|rse|use)|u(?:|ghes)|y(?:att|undai)|bo|dfc(?:|bank)|gtv|sbc)|i(?:c(?:[eu]|bc)|[dloq]|e(?:|ee)|m(?:|amat|db|mo(?:|bilien))|n(?:|[cgk]|f(?:o|initi)|s(?:titute|ur(?:e|ance))|t(?:|ernational|uit)|dustries|vestments)|r(?:|ish)|s(?:|t(?:|anbul)|maili)|t(?:|v|au)|bm|fm|kano|piranga)|j(?:a(?:guar|va)|e(?:|ep|tzt|welry)|m(?:|p)|o(?:|b(?:s|urg)|[ty])|p(?:|morgan|rs)|u(?:egos|niper)|cb|io|ll|nj)|k(?:e(?:|rry(?:hotels|logistics|properties))|[ghmnwz]|i(?:|[am]|ds|nd(?:er|le)|tchen|wi)|o(?:eln|matsu|sher)|p(?:|n|mg)|r(?:|d|ed)|y(?:|oto)|aufen|ddi|fh|uokgroup)|l(?:a(?:|m(?:borghini|er)|n(?:c(?:aster|ia)|d(?:|rover)|xess)|t(?:|ino|robe)|w(?:|yer)|caixa|salle)|[bckrsvy]|e(?:g(?:o|al)|ase|clerc|frak|xus)|i(?:|m(?:o|ited)|n(?:k|coln)|v(?:e|ing)|dl|fe(?:|insurance|style)|ghting|ke|lly|psy)|l(?:[cp])|o(?:c(?:ker|us)|l|an(?:|s)|ndon|tt(?:[eo])|ve)|t(?:|d(?:|a))|u(?:|x(?:e|ury)|ndbeck)|ds|gbt|pl(?:|financial))|m(?:a(?:|i(?:f|son)|n(?:|agement|go)|p|r(?:ket(?:|s|ing)|riott|shalls)|drid|keup|serati|ttel)|c(?:|kinsey)|[dghknp-rv-z]|e(?:|d(?:|ia)|m(?:e|orial)|n(?:|u)|et|lbourne|rckmsd)|i(?:l|n(?:[it])|t(?:|subishi)|ami|crosoft)|l(?:|[bs])|m(?:|a)|o(?:|[eim]|n(?:ash|ey|ster)|r(?:mon|tgage)|v(?:|ie)|bi(?:|le)|da|scow|to(?:|rcycles))|s(?:|d)|t(?:|[nr])|u(?:|s(?:eum|ic)|tual)|ba)|n(?:a(?:|b|goya|me|tura|vy)|[clpuz]|e(?:|c|t(?:|bank|flix|work)|w(?:|s)|x(?:t(?:|direct)|us)|ustar)|f(?:|l)|g(?:|o)|i(?:|k(?:e|on)|co|nja|ssa(?:[ny]))|o(?:|w(?:|ruz|tv)|kia|rt(?:hwesternmutual|on))|r(?:|[aw])|ba|hk|tt|yc)|o(?:b(?:i|server)|l(?:ayan(?:|group)|dnavy|lo)|m(?:|ega)|n(?:[eg]|l(?:|ine))|r(?:a(?:cle|nge)|g(?:|anic)|igins)|t(?:t|suka)|ffice|kinawa|oo|pen|saka|vh)|p(?:a(?:|r(?:s|t(?:[sy]|ners)|is)|y|ge|nasonic|ssagens)|e(?:|t)|f(?:|izer)|[gkmsty]|h(?:|d|o(?:ne|to(?:|s|graphy))|armacy|ilips|ysio)|i(?:c(?:s|t(?:et|ures))|d|n(?:|[gk])|oneer|zza)|l(?:|a(?:y(?:|station)|ce)|u(?:s|mbing))|[nw](?:|c)|o(?:hl|ker|litie|rn|st)|r(?:|a(?:merica|xi)|o(?:|d(?:|uctions)|f|gressive|mo|pert(?:y|ies)|tection)|u(?:|dential)|ess|ime)|ccw|ub)|q(?:a|pon|ue(?:bec|st))|r(?:a(?:cing|dio)|e(?:|a(?:d|l(?:t(?:y|or)|estate))|d(?:|stone|umbrella)|i(?:t|se(?:|n))|n(?:|t(?:|als))|p(?:air|ort|ublican)|cipes|hab|liance|st(?:|aurant)|view(?:|s)|xroth)|i(?:c(?:h(?:|ardli)|oh)|[lop])|o(?:|c(?:her|ks)|deo|gers|om)|s(?:|vp)|u(?:|n|gby|hr)|w(?:|e)|yukyu)|s(?:a(?:|l(?:e|on)|n(?:dvik(?:|coromant)|ofi)|[ps]|arland|fe(?:|ty)|kura|ms(?:club|ung)|rl|ve|xo)|b(?:|[is])|c(?:|[ab]|h(?:o(?:larships|ol)|aeffler|midt|ule|warz)|ience|ot)|[dgjsvxz]|e(?:|a(?:t|rch)|w|x(?:|y)|cur(?:e|ity)|ek|lect|ner|rvices|ven)|h(?:|a(?:w|ngrila|rp)|i(?:a|ksha)|o(?:p(?:|ping)|w(?:|time)|es|uji)|ell)|i(?:|n(?:a|gles)|lk|te)|k(?:|i(?:|n)|y(?:|pe))|l(?:|ing)|m(?:|art|ile)|n(?:|cf)|o(?:|c(?:cer|ial)|l(?:ar|utions)|n(?:[gy])|y|ft(?:bank|ware)|hu)|p(?:a(?:|ce)|o(?:t|rt))|r(?:|l)|t(?:|a(?:r|da|ples|te(?:bank|farm))|c(?:|group)|o(?:r(?:e|age)|ckholm)|ream|ud(?:y|io)|yle)|u(?:|r(?:f|gery)|cks|pp(?:l(?:y|ies)|ort)|zuki)|w(?:atch|iss)|y(?:|dney|stems)|fr)|t(?:a(?:b|t(?:a(?:r|motors)|too)|x(?:|i)|ipei|lk|obao|rget)|c(?:|i)|d(?:|k)|e(?:l|am|ch(?:|nology)|masek|nnis|va)|[fglntwz]|h(?:|d|eat(?:er|re))|i(?:r(?:es|ol)|aa|ckets|enda|ffany|ps)|j(?:|x|maxx)|k(?:|maxx)|m(?:|all)|o(?:|p|y(?:s|ota)|day|kyo|ols|ray|shiba|tal|urs|wn)|r(?:|a(?:d(?:e|ing)|ining|vel(?:|channel|ers(?:|insurance)))|v|ust)|u(?:i|be|nes|shu)|v(?:|s))|u(?:[agksyz]|b(?:s|ank)|n(?:i(?:com|versity)|o)|ol|ps)|v(?:a(?:|n(?:a|guard)|cations)|[cgn]|e(?:|r(?:isign|sicherung|mögensberat(?:er|ung))|t|gas|ntures)|i(?:|[gnp]|s(?:a|ion)|v(?:[ao])|ajes|deo|king|llas|rgin)|o(?:l(?:kswagen|vo)|t(?:[eo]|ing)|dka|yage)|u(?:|elos)|laanderen)|w(?:a(?:l(?:es|mart|ter)|ng(?:|gou)|tch(?:|es))|e(?:b(?:cam|er|site)|d(?:|ding)|i(?:r|bo)|ather(?:|channel))|[fs]|i(?:n(?:|e|dows|ners)|en|ki|lliamhill)|o(?:r(?:k(?:|s)|ld)|w|lterskluwer|odside)|t(?:[cf])|hoswho|me)|x(?:i(?:n|huan)|box|erox|finity|n--(?:1(?:1b4c3d|ck2e1b|qqw23a)|3(?:0rr7y|bst00m|ds443g|e0b707e|hcrj9c|pxu8k)|4(?:5(?:br(?:5cyl|j9c)|q11c)|2c2d9a|dbrk0ce|gbrim)|5(?:4b7fta0cc|5q(?:w42g|x5d)|su34j936bgsg|tzm5g)|6(?:frz82g|qq986b3xl)|8(?:0a(?:s(?:ehdb|wg)|dxhks|o21a|qecdr1a)|y0a063a)|9(?:0a(?:e|3ac|is)|dbq2a|et52u|krt00a)|b(?:4w605ferd|ck1b9a5dre4c)|c(?:1avg|2br7g|ck(?:2b3b|wcxetd)|g4bki|lchc0ea0b2g2a9gcd|zr(?:694b|s0t|u2d))|e(?:1a4c|ckvdtc9d|fvy88h)|f(?:z(?:c2c9e2c|ys8d69uvgm)|ct429k|hbei|iq(?:228c5hs|64b|s8s|z9s)|jq720a|lw351e|pcrj9c3d)|g(?:2xx48c|ckr3f0f|ecrj9c|k3at1e)|h(?:2br(?:eg3eve|j9c(?:|8c))|xt814e)|i(?:1b6b1a6a2e|mr513n|o0a7i)|j(?:1a(?:ef|mh)|6w193g|lq480n2rg|vr189m)|k(?:p(?:r(?:w13d|y57d)|ut3i)|crx77d1x4a)|l(?:1acc|gbbat1ad8j)|m(?:gb(?:a(?:a(?:kc7dvf|m7a8h)|3a(?:3ejt|4f16a)|7c0bbn0a|b2bd|h1a3hjkrd|i9azgqp6j|yh7gpa)|c(?:0a9azcg|a7dzdo|pq6gpa1a)|t(?:3dhd|x2b)|9awbf|bh1a(?:|71e)|erp4a5d4ar|gu82a|i4ecexp|pl2fh|x4cd0ab)|ix891f|k1bu44c|xtq1m)|n(?:gb(?:c5azd|e9e0a|rx)|ode|qv7f(?:|s00ema)|yqy26a)|o(?:3cw4h|gbpf8fl|tu796d)|p(?:1a(?:i|cf)|gbs0dh|ssy2u)|q(?:7ce6a|9jyb4c|cka1pmc|xa(?:m|6a))|r(?:hqv96g|ovu88b|vc1e0am3e)|s(?:9brj9c|es554g)|t(?:60b56a|ckwe|iq49xqyj)|v(?:ermgensberat(?:er-ctb|ung-pwb)|hquv|uq861b)|w(?:4r(?:85el8fhu5dnra|s40l)|gb(?:h1c|l6a))|x(?:hq521b|kc2(?:al3hye2a|dl3a5ee0h))|y(?:9a3aq|fro4i67o|gbi2ammx)|2scrj9c|d1a(?:cj3b|lf)|unup4y|zfr164b)|xx|yz)|م(?:و(?:قع|ريتانيا)|ليسيا|صر)|公(?:[益司])|香(?:港|格里拉)|网(?:[站店络址])|м(?:о(?:н|сква)|кд)|к(?:атолик|ом)|о(?:нлайн|рг)|с(?:айт|рб)|б(?:г|ел)|商(?:[标店城])|新(?:闻|加坡)|ك(?:وم|اثوليك)|中(?:[信国國]|文网)|台(?:[湾灣])|ا(?:ل(?:جزائر|عليان|اردن|مغرب|بحرين|سعودية)|رامكو|یران|تصالات|مارات|بوظبي)|ع(?:ر(?:ب|اق)|مان)|ب(?:ا(?:زار|رت)|ھارت|يتك)|닷(?:[컴넷])|政(?:[府务])|р(?:ф|ус)|ε(?:[υλ])|இ(?:லங்கை|ந்தியா)|y(?:a(?:chts|hoo|maxun|ndex)|[et]|o(?:u(?:|tube)|dobashi|ga|kohama)|un)|z(?:a(?:|ppos|ra)|[mw]|ero|ip|one|uerich)|कॉम|セール|佛山|ಭಾರತ|慈善|集团|在线|한국|ଭାରତ|点看|คอม|ভা(?:ৰত|রত)|八卦|ישראל|বাংলা|移动|我爱你|қаз|联通|קום|时尚|微博|淡马锡|ファッション|नेट|ストア|アマゾン|삼성|சிங்கப்பூர்|дети|ею|ポイント|家電|娱乐|谷歌|భారత్|ලංකා|電訊盈科|购物|クラウド|ભારત|通販|भार(?:त(?:|म्)|ोत)|संगठन|餐厅|укр|亚马逊|食品|飞利浦|手机|پاکستان|ڀارت|سو(?:دان|رية)|همراه|澳門|شبكة|გე|机构|组织机构|健康|ไทย|招聘|تونس|大拿|ລາວ|みんな|グーグル|世界|書籍|ഭാരതം|ਭਾਰਤ|コム|天主教|游戏|企业|信息|嘉里(?:|大酒店)|قطر|广东|հայ|فلسطين))";

    /// <summary>
    /// Shared default <see cref="TldLinkFilter"/> instance initialized with <see cref="DefaultIanaTldPattern"/>.
    /// </summary>
    public static TldLinkFilter Default { get; } = CreateCore(DefaultIanaTldPattern, includeAntiWorkaroundTlds: true);

    /// <summary>
    /// Standard trailing punctuation characters trimmed from matched URLs.
    /// </summary>
    private static readonly char[] _trailingUrlTrimChars = ['.', ',', '!', '?', ';', ':', ')', ']', '}', '\'', '"'];

    /// <summary>
    /// Standard <see cref="RegexOptions"/> enforced across all link detection regular expressions.
    /// </summary>
    private const RegexOptions _regexOptions =
        RegexOptions.NonBacktracking | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>
    /// Compiled <see cref="Regex"/> list validating an exact TLD token against the configured TLD set.
    /// </summary>
    private readonly IReadOnlyList<Regex> _tldValidationRegexes;

    /// <summary>
    /// Whether anti-workaround leetspeak TLD variants (such as <c>c0m</c> or <c>n3t</c>) are also treated as matched TLDs.
    /// </summary>
    private readonly bool _includeAntiWorkaroundTlds;

    /// <summary>
    /// Initializes a new instance of the <see cref="TldLinkFilter"/> class with the default IANA TLD set.
    /// </summary>
    public TldLinkFilter()
        : this(Default._tldValidationRegexes, Default._includeAntiWorkaroundTlds)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TldLinkFilter"/> class with precompiled TLD validation regular expressions.
    /// </summary>
    /// <param name="tldValidationRegexes">Exact-match TLD validation regexes.</param>
    /// <param name="includeAntiWorkaroundTlds">Whether anti-workaround leetspeak TLD variants should be matched.</param>
    private TldLinkFilter(IReadOnlyList<Regex> tldValidationRegexes, bool includeAntiWorkaroundTlds)
    {
        this._tldValidationRegexes = tldValidationRegexes;
        this._includeAntiWorkaroundTlds = includeAntiWorkaroundTlds;
    }

    /// <summary>
    /// Creates a <see cref="TldLinkFilter"/> compiled from a TLD pattern string generated by <c>TldRegexUpdater</c>.
    /// </summary>
    /// <param name="tldPattern">The TLD alternation or named <c>(?&lt;tld&gt;...)</c> group pattern.</param>
    /// <returns>A compiled <see cref="TldLinkFilter"/> instance.</returns>
    public static TldLinkFilter CreateFromTldPattern(string tldPattern)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tldPattern);
        return CreateCore(tldPattern, includeAntiWorkaroundTlds: false);
    }

    /// <summary>
    /// Evaluates <paramref name="text"/> against link detection and <paramref name="allowedDomains"/>, returning the first non-allowlisted link match or <see langword="null"/> if all detected links are allowed.
    /// </summary>
    /// <param name="text">The message or payload text to inspect.</param>
    /// <param name="allowedDomains">Optional workspace allowlist of permitted domain names or wildcard patterns.</param>
    /// <param name="mode">The link detection aggressiveness mode (defaults to <see cref="LinkFilterMode.Strict"/>).</param>
    /// <returns>The first non-allowlisted <see cref="LinkFilterMatch"/>, or <see langword="null"/> if allowed.</returns>
    public LinkFilterMatch? FindFirstDisallowedLink(
        string? text,
        IEnumerable<string>? allowedDomains = null,
        LinkFilterMode mode = LinkFilterMode.Strict)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string normalized = UnicodeHomoglyphNormalizer.Normalize(text);
        List<string> normalizedAllowlist = NormalizeAllowlist(allowedDomains);
        List<LinkFilterMatch> matches = this.CollectMatches(normalized, mode);

        foreach (LinkFilterMatch match in matches)
        {
            if (match.IsObfuscated)
            {
                return match;
            }

            if (!IsHostAllowed(match.Host, normalizedAllowlist))
            {
                return match;
            }
        }

        return null;
    }

    /// <summary>
    /// Extracts all detected URL and domain matches from <paramref name="text"/> in left-to-right order.
    /// </summary>
    /// <param name="text">The message or payload text to inspect.</param>
    /// <param name="mode">The link detection aggressiveness mode (defaults to <see cref="LinkFilterMode.Strict"/>).</param>
    /// <returns>A read-only list of detected <see cref="LinkFilterMatch"/> records.</returns>
    public IReadOnlyList<LinkFilterMatch> FindAllLinks(string? text, LinkFilterMode mode = LinkFilterMode.Strict)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        string normalized = UnicodeHomoglyphNormalizer.Normalize(text);
        return this.CollectMatches(normalized, mode);
    }

    /// <summary>
    /// Builds a <see cref="TldLinkFilter"/> from a TLD regex pattern with optional anti-workaround leetspeak TLD matching.
    /// </summary>
    /// <param name="tldPattern">The raw TLD alternation or named group pattern.</param>
    /// <param name="includeAntiWorkaroundTlds">Whether anti-workaround leetspeak TLDs should be recognized.</param>
    /// <returns>A compiled <see cref="TldLinkFilter"/> instance.</returns>
    private static TldLinkFilter CreateCore(string tldPattern, bool includeAntiWorkaroundTlds)
    {
        string trimmed = tldPattern.Trim();
        List<Regex> validationRegexes = CompileTldValidationRegexes(trimmed);
        return new TldLinkFilter(validationRegexes.AsReadOnly(), includeAntiWorkaroundTlds);
    }

    /// <summary>
    /// Compiles a TLD pattern into one or more <see cref="RegexOptions.NonBacktracking"/> exact-match regular expressions, automatically splitting large alternations to stay under the automata node limit.
    /// </summary>
    /// <param name="tldPattern">The raw TLD pattern or named <c>(?&lt;tld&gt;...)</c> group.</param>
    /// <returns>A list of compiled <see cref="Regex"/> instances.</returns>
    private static List<Regex> CompileTldValidationRegexes(string tldPattern)
    {
        string unwrapped = UnwrapTldGroup(tldPattern);
        List<string> branches = SplitTopLevelAlternations(unwrapped);
        if (branches.Count <= 1)
        {
            return [new($"^(?:{unwrapped})$", _regexOptions, FilterValidator.DefaultMatchTimeout)];
        }

        List<Regex> compiled = [];
        CompileBranchRange(branches, 0, branches.Count, compiled);
        return compiled;
    }

    /// <summary>
    /// Compiles a contiguous slice of top-level alternation branches, bisecting recursively if the automata exceeds <see cref="RegexOptions.NonBacktracking"/> node limits.
    /// </summary>
    /// <param name="branches">All top-level alternation branches.</param>
    /// <param name="start">Inclusive start branch index.</param>
    /// <param name="count">Number of branches in this slice.</param>
    /// <param name="output">Target list receiving compiled regular expressions.</param>
    private static void CompileBranchRange(List<string> branches, int start, int count, List<Regex> output)
    {
        string joined = string.Join('|', branches.Skip(start).Take(count));
        try
        {
            Regex regex = new($"^(?:{joined})$", _regexOptions, FilterValidator.DefaultMatchTimeout);
            output.Add(regex);
        }
        catch (NotSupportedException) when (count > 1)
        {
            int leftCount = count / 2;
            CompileBranchRange(branches, start, leftCount, output);
            CompileBranchRange(branches, start + leftCount, count - leftCount, output);
        }
    }

    /// <summary>
    /// Strips matching outer <c>(?&lt;tld&gt;...)</c> and <c>(?:...)</c> group wrappers from a TLD regex pattern.
    /// </summary>
    /// <param name="pattern">The input TLD pattern.</param>
    /// <returns>The unwrapped inner alternation pattern.</returns>
    private static string UnwrapTldGroup(string pattern)
    {
        string current = pattern.Trim();
        if (current.StartsWith("(?<tld>", StringComparison.Ordinal) && IsSingleBalancedGroup(current))
        {
            current = current["(?<tld>".Length..^1];
        }

        while (current.StartsWith("(?:", StringComparison.Ordinal) && IsSingleBalancedGroup(current))
        {
            current = current["(?:".Length..^1];
        }

        return current;
    }

    /// <summary>
    /// Determines whether <paramref name="pattern"/> is enclosed by a single matching outer parenthesis pair.
    /// </summary>
    /// <param name="pattern">The pattern to inspect.</param>
    /// <returns><see langword="true"/> if the opening parenthesis at index 0 closes at the final character; otherwise, <see langword="false"/>.</returns>
    private static bool IsSingleBalancedGroup(string pattern)
    {
        if (pattern.Length < 2 || pattern[0] != '(' || pattern[^1] != ')')
        {
            return false;
        }

        int depth = 0;
        bool inCharClass = false;
        for (int i = 0; i < pattern.Length; i++)
        {
            char ch = pattern[i];
            if (ch == '\\' && (i + 1) < pattern.Length)
            {
                i++;
                continue;
            }

            if (inCharClass)
            {
                if (ch == ']')
                {
                    inCharClass = false;
                }

                continue;
            }

            if (ch == '[')
            {
                inCharClass = true;
            }
            else if (ch == '(')
            {
                depth++;
            }
            else if (ch == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return i == pattern.Length - 1;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// Splits a regex pattern at top-level <c>|</c> alternation operators outside groups and character classes.
    /// </summary>
    /// <param name="pattern">The unwrapped regex pattern.</param>
    /// <returns>The list of top-level alternation branches.</returns>
    private static List<string> SplitTopLevelAlternations(string pattern)
    {
        List<string> branches = [];
        int depth = 0;
        bool inCharClass = false;
        int segmentStart = 0;

        for (int i = 0; i < pattern.Length; i++)
        {
            char ch = pattern[i];
            if (ch == '\\' && (i + 1) < pattern.Length)
            {
                i++;
                continue;
            }

            if (inCharClass)
            {
                if (ch == ']')
                {
                    inCharClass = false;
                }

                continue;
            }

            if (ch == '[')
            {
                inCharClass = true;
            }
            else if (ch == '(')
            {
                depth++;
            }
            else if (ch == ')')
            {
                if (depth > 0)
                {
                    depth--;
                }
            }
            else if (ch == '|' && depth == 0)
            {
                string branch = pattern[segmentStart..i];
                if (!string.IsNullOrEmpty(branch))
                {
                    branches.Add(branch);
                }

                segmentStart = i + 1;
            }
        }

        string tail = pattern[segmentStart..];
        if (!string.IsNullOrEmpty(tail))
        {
            branches.Add(tail);
        }

        return branches;
    }

    /// <summary>
    /// Collects non-overlapping standard, scheme-less, and obfuscated domain matches from normalized text according to <paramref name="mode"/>.
    /// </summary>
    /// <param name="normalizedText">The Unicode-normalized input text.</param>
    /// <param name="mode">The link detection aggressiveness mode.</param>
    /// <returns>Ordered list of <see cref="LinkFilterMatch"/> hits.</returns>
    private List<LinkFilterMatch> CollectMatches(string normalizedText, LinkFilterMode mode)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported link filter mode.");
        }

        List<LinkFilterMatch> results = [];
        List<(int Start, int End)> coveredRanges = [];

        foreach (Match match in StandardUrlRegex().Matches(normalizedText))
        {
            string trimmed = TrimTrailingPunctuation(match.Value);
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                continue;
            }

            bool hasObfuscatedSeparator = mode == LinkFilterMode.Strict && ObfuscatedSeparatorRegex().IsMatch(trimmed);
            string host = ExtractHost(trimmed, hasObfuscatedSeparator);
            if (string.IsNullOrEmpty(host))
            {
                continue;
            }

            results.Add(new LinkFilterMatch(trimmed, host, hasObfuscatedSeparator, match.Index));
            coveredRanges.Add((match.Index, match.Index + trimmed.Length));
        }

        switch (mode)
        {
            case LinkFilterMode.Basic:
                foreach (Match match in BasicDomainCandidateRegex().Matches(normalizedText))
                {
                    if (Overlaps(coveredRanges, match.Index, match.Length))
                    {
                        continue;
                    }

                    string rawTld = match.Groups["tld"].Value;
                    if (!rawTld.Any(char.IsLetter))
                    {
                        continue;
                    }

                    string trimmed = TrimTrailingPunctuation(match.Value);
                    string host = ExtractHost(trimmed, isObfuscated: false);
                    if (!string.IsNullOrEmpty(host))
                    {
                        results.Add(new LinkFilterMatch(trimmed, host, IsObfuscated: false, match.Index));
                        coveredRanges.Add((match.Index, match.Index + trimmed.Length));
                    }
                }

                break;

            case LinkFilterMode.Moderate:
                foreach (Match match in ModerateSchemeLessDomainCandidateRegex().Matches(normalizedText))
                {
                    if (Overlaps(coveredRanges, match.Index, match.Length))
                    {
                        continue;
                    }

                    string rawTld = match.Groups["tld"].Value;
                    if (!this.IsStrictIanaTldOnly(rawTld))
                    {
                        continue;
                    }

                    string trimmed = TrimTrailingPunctuation(match.Value);
                    string host = ExtractHost(trimmed, isObfuscated: false);
                    if (!string.IsNullOrEmpty(host))
                    {
                        results.Add(new LinkFilterMatch(trimmed, host, IsObfuscated: false, match.Index));
                        coveredRanges.Add((match.Index, match.Index + trimmed.Length));
                    }
                }

                break;

            case LinkFilterMode.Strict:
                foreach (Match match in ObfuscatedDomainCandidateRegex().Matches(normalizedText))
                {
                    if (Overlaps(coveredRanges, match.Index, match.Length))
                    {
                        continue;
                    }

                    string rawTld = match.Groups["tld"].Value;
                    if (!this.IsMatchedTld(rawTld, out bool isAntiWorkaround))
                    {
                        continue;
                    }

                    string trimmed = TrimTrailingPunctuation(match.Value);
                    string host = ExtractHost(trimmed, isObfuscated: true);
                    if (!string.IsNullOrEmpty(host))
                    {
                        results.Add(new LinkFilterMatch(trimmed, host, IsObfuscated: true || isAntiWorkaround, match.Index));
                        coveredRanges.Add((match.Index, match.Index + trimmed.Length));
                    }
                }

                foreach (Match match in SchemeLessDomainCandidateRegex().Matches(normalizedText))
                {
                    if (Overlaps(coveredRanges, match.Index, match.Length))
                    {
                        continue;
                    }

                    string rawTld = match.Groups["tld"].Value;
                    if (!this.IsMatchedTld(rawTld, out bool isAntiWorkaround))
                    {
                        continue;
                    }

                    string trimmed = TrimTrailingPunctuation(match.Value);
                    string host = ExtractHost(trimmed, isObfuscated: isAntiWorkaround);
                    if (!string.IsNullOrEmpty(host))
                    {
                        results.Add(new LinkFilterMatch(trimmed, host, isAntiWorkaround, match.Index));
                        coveredRanges.Add((match.Index, match.Index + trimmed.Length));
                    }
                }

                break;
            default:
                break;
        }

        results.Sort(static (a, b) => a.Index.CompareTo(b.Index));
        return results;
    }

    /// <summary>
    /// Validates whether a non-spaced TLD token matches <see cref="_tldValidationRegexes"/> without internal-whitespace compaction or anti-workaround variants.
    /// </summary>
    /// <param name="rawTld">The raw captured TLD token.</param>
    /// <returns><see langword="true"/> if the candidate TLD matches the configured TLD set; otherwise, <see langword="false"/>.</returns>
    private bool IsStrictIanaTldOnly(string rawTld)
    {
        if (string.IsNullOrWhiteSpace(rawTld))
        {
            return false;
        }

        foreach (Regex tldRegex in this._tldValidationRegexes)
        {
            if (tldRegex.IsMatch(rawTld))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Validates whether a candidate TLD suffix (with optional internal spaces removed) matches the configured TLD set or anti-workaround variants.
    /// </summary>
    /// <param name="rawTld">The raw captured TLD token.</param>
    /// <param name="isAntiWorkaround">Outputs <see langword="true"/> if matched via spacing or leetspeak obfuscation.</param>
    /// <returns><see langword="true"/> if the candidate TLD is recognized; otherwise, <see langword="false"/>.</returns>
    private bool IsMatchedTld(string rawTld, out bool isAntiWorkaround)
    {
        if (string.IsNullOrWhiteSpace(rawTld))
        {
            isAntiWorkaround = false;
            return false;
        }

        bool hadInternalWhitespace = rawTld.Any(char.IsWhiteSpace);
        string compactTld = hadInternalWhitespace
            ? WhitespaceRegex().Replace(rawTld, string.Empty)
            : rawTld;

        if (this.IsStrictIanaTldOnly(compactTld))
        {
            isAntiWorkaround = hadInternalWhitespace;
            return true;
        }

        if (this._includeAntiWorkaroundTlds && AntiWorkaroundTldRegex().IsMatch(compactTld))
        {
            isAntiWorkaround = true;
            return true;
        }

        isAntiWorkaround = false;
        return false;
    }

    /// <summary>
    /// Determines whether a candidate span overlaps any already-recorded match range.
    /// </summary>
    /// <param name="ranges">Existing covered character ranges.</param>
    /// <param name="start">Candidate start index.</param>
    /// <param name="length">Candidate length.</param>
    /// <returns><see langword="true"/> if overlapping; otherwise, <see langword="false"/>.</returns>
    private static bool Overlaps(List<(int Start, int End)> ranges, int start, int length)
    {
        int end = start + length;
        foreach ((int rStart, int rEnd) in ranges)
        {
            if (start < rEnd && end > rStart)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Trims trailing sentence punctuation from a matched URL token.
    /// </summary>
    /// <param name="value">The raw matched token.</param>
    /// <returns>The trimmed token.</returns>
    private static string TrimTrailingPunctuation(string value) =>
        value.TrimEnd(_trailingUrlTrimChars);

    /// <summary>
    /// Extracts the normalized lowercase host from a URL or domain token.
    /// </summary>
    /// <param name="token">The matched URL or domain token.</param>
    /// <param name="isObfuscated">Whether the token contains obfuscated dot markers.</param>
    /// <returns>The normalized host string, or an empty string if extraction failed.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Domain hostnames are normalized to lowercase invariant.")]
    private static string ExtractHost(string token, bool isObfuscated)
    {
        string candidate = isObfuscated
            ? ObfuscatedSeparatorRegex().Replace(token, ".")
            : token;

        string uriCandidate = candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)
                ? candidate
                : $"http://{candidate}";

        if (Uri.TryCreate(uriCandidate, UriKind.Absolute, out Uri? uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri.Host.TrimEnd('.').ToLowerInvariant();
        }

        int slashIndex = candidate.IndexOf('/', StringComparison.Ordinal);
        string hostOnly = slashIndex >= 0 ? candidate[..slashIndex] : candidate;
        return hostOnly.Trim().TrimEnd('.').ToLowerInvariant();
    }

    /// <summary>
    /// Normalizes workspace allowlist entries into host patterns.
    /// </summary>
    /// <param name="allowedDomains">The configured allowed domain strings.</param>
    /// <returns>A normalized list of domain entries.</returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase", Justification = "Domain hostnames are normalized to lowercase invariant.")]
    private static List<string> NormalizeAllowlist(IEnumerable<string>? allowedDomains)
    {
        if (allowedDomains is null)
        {
            return [];
        }

        List<string> normalized = [];
        foreach (string rawEntry in allowedDomains)
        {
            if (string.IsNullOrWhiteSpace(rawEntry))
            {
                continue;
            }

            string trimmed = rawEntry.Trim().ToLowerInvariant();
            if (trimmed.StartsWith("http://", StringComparison.Ordinal)
                || trimmed.StartsWith("https://", StringComparison.Ordinal)
                || trimmed.StartsWith("ftp://", StringComparison.Ordinal))
            {
                if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri) && !string.IsNullOrWhiteSpace(uri.Host))
                {
                    normalized.Add(uri.Host.TrimEnd('.'));
                }

                continue;
            }

            int slashIndex = trimmed.IndexOf('/', StringComparison.Ordinal);
            string hostPattern = slashIndex >= 0 ? trimmed[..slashIndex] : trimmed;
            hostPattern = hostPattern.TrimEnd('.');
            if (!string.IsNullOrWhiteSpace(hostPattern))
            {
                normalized.Add(hostPattern);
            }
        }

        return normalized;
    }

    /// <summary>
    /// Determines whether <paramref name="host"/> matches any entry in <paramref name="allowlist"/> via exact host or subdomain matching.
    /// </summary>
    /// <param name="host">The normalized matched host.</param>
    /// <param name="allowlist">The normalized allowed domain entries.</param>
    /// <returns><see langword="true"/> if allowlisted; otherwise, <see langword="false"/>.</returns>
    private static bool IsHostAllowed(string host, List<string> allowlist)
    {
        if (allowlist.Count == 0)
        {
            return false;
        }

        foreach (string allowed in allowlist)
        {
            if (allowed.StartsWith("*.", StringComparison.Ordinal))
            {
                string baseDomain = allowed[2..];
                if (!string.IsNullOrEmpty(baseDomain)
                    && host.EndsWith("." + baseDomain, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                continue;
            }

            if (string.Equals(host, allowed, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + allowed, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Gets the built-in link detection regular expressions used by <see cref="TldLinkFilter"/> for diagnostic and timeout verification.
    /// </summary>
    internal static IReadOnlyList<Regex> BuiltInRegexes =>
    [
        StandardUrlRegex(),
        BasicDomainCandidateRegex(),
        ModerateSchemeLessDomainCandidateRegex(),
        SchemeLessDomainCandidateRegex(),
        ObfuscatedDomainCandidateRegex(),
        ObfuscatedSeparatorRegex(),
        AntiWorkaroundTldRegex(),
        WhitespaceRegex(),
    ];

    /// <summary>
    /// Source-generated linear-time regular expression matching standard <c>http://</c>, <c>https://</c>, <c>ftp://</c>, and <c>www.</c> URLs.
    /// </summary>
    [GeneratedRegex(@"\b(?:(?:https?|ftp)://|www\.)[^\s<>""'`]+", _regexOptions, FilterValidator._defaultMatchTimeoutMilliseconds)]
    private static partial Regex StandardUrlRegex();

    /// <summary>
    /// Source-generated linear-time regular expression matching basic <c>[word].[word]</c> host patterns without IANA TLD lookup.
    /// </summary>
    [GeneratedRegex(@"\b(?:[a-z0-9\p{L}_-]+\.)+(?<tld>[a-z0-9\p{L}_-]{2,})\b(?:/[^\s<>""']*)?", _regexOptions, FilterValidator._defaultMatchTimeoutMilliseconds)]
    private static partial Regex BasicDomainCandidateRegex();

    /// <summary>
    /// Source-generated linear-time regular expression matching non-spaced candidate scheme-less domain names.
    /// </summary>
    [GeneratedRegex(@"\b(?:[a-z0-9\p{L}-]+\.)+(?<tld>[a-z0-9\p{L}-]{2,})\b(?:/[^\s<>""']*)?", _regexOptions, FilterValidator._defaultMatchTimeoutMilliseconds)]
    private static partial Regex ModerateSchemeLessDomainCandidateRegex();

    /// <summary>
    /// Source-generated linear-time regular expression matching candidate scheme-less domain names (including spaced-letter TLDs like <c>example.c o m</c>).
    /// </summary>
    [GeneratedRegex(@"\b(?:[a-z0-9\p{L}-]+\.)+(?<tld>[a-z0-9\p{L}-]{2,}|(?:[a-z0-9]\s){1,5}[a-z0-9])\b(?:/[^\s<>""']*)?", _regexOptions, FilterValidator._defaultMatchTimeoutMilliseconds)]
    private static partial Regex SchemeLessDomainCandidateRegex();

    /// <summary>
    /// Source-generated linear-time regular expression matching candidate domains separated by obfuscated dots (<c>[.]</c>, <c>(dot)</c>, or whitespace before dot).
    /// </summary>
    [GeneratedRegex(@"\b(?:[a-z0-9\p{L}-]+(?:\s*(?:\[\.\]|\(\.\)|\{\.\}|\[dot\]|\(dot\)|\{dot\})\s*|\s+\.\s*|\.))*(?:[a-z0-9\p{L}-]+(?:\s*(?:\[\.\]|\(\.\)|\{\.\}|\[dot\]|\(dot\)|\{dot\})\s*|\s+\.\s*))(?<tld>[a-z0-9\p{L}-]{2,}|(?:[a-z0-9]\s){1,5}[a-z0-9])\b(?:/[^\s<>""']*)?", _regexOptions, FilterValidator._defaultMatchTimeoutMilliseconds)]
    private static partial Regex ObfuscatedDomainCandidateRegex();

    /// <summary>
    /// Source-generated linear-time regular expression matching obfuscated dot separators.
    /// </summary>
    [GeneratedRegex(@"\s*(?:\[\.\]|\(\.\)|\{\.\}|\[dot\]|\(dot\)|\{dot\})\s*|\s+\.\s*", _regexOptions, FilterValidator._defaultMatchTimeoutMilliseconds)]
    private static partial Regex ObfuscatedSeparatorRegex();

    /// <summary>
    /// Source-generated linear-time regular expression matching anti-workaround leetspeak TLD variants.
    /// </summary>
    [GeneratedRegex(@"^(?:c[o0]m|n[e3]t|[o0]rg|[i1l]nf[o0]|b[e3]|c[o0]|c0|0m|3t|nf0|nfo|1nf0)$", _regexOptions, FilterValidator._defaultMatchTimeoutMilliseconds)]
    private static partial Regex AntiWorkaroundTldRegex();

    /// <summary>
    /// Source-generated regular expression matching whitespace characters when compacting spaced TLDs.
    /// </summary>
    [GeneratedRegex(@"\s+", _regexOptions, FilterValidator._defaultMatchTimeoutMilliseconds)]
    private static partial Regex WhitespaceRegex();
}
