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
using System.Text;
using System.Text.Json.Serialization;

namespace StreamActions.YouTube.Api.LiveStreams.Objects;

/// <summary>
/// Contains RTMP/HLS/DASH ingestion endpoint URLs and the stream key for a YouTube live stream.
/// </summary>
public sealed record LiveStreamIngestionInfo
{
    /// <summary>
    /// The backup ingestion URL.
    /// </summary>
    [JsonPropertyName("backupIngestionAddress")]
    public string? BackupIngestionAddress { get; init; }

    /// <summary>
    /// The primary ingestion URL.
    /// </summary>
    [JsonPropertyName("ingestionAddress")]
    public string? IngestionAddress { get; init; }

    /// <summary>
    /// The RTMPS backup ingestion URL, if available.
    /// </summary>
    [JsonPropertyName("rtmpsBackupIngestionAddress")]
    public string? RtmpsBackupIngestionAddress { get; init; }

    /// <summary>
    /// The RTMPS primary ingestion URL, if available.
    /// </summary>
    [JsonPropertyName("rtmpsIngestionAddress")]
    public string? RtmpsIngestionAddress { get; init; }

    /// <summary>
    /// The secret stream name/key used by the encoder to authenticate ingestion.
    /// </summary>
    [JsonPropertyName("streamName")]
    public string? StreamName { get; init; }

    /// <summary>
    /// Formats record members while redacting the sensitive <see cref="StreamName"/> key.
    /// </summary>
    /// <param name="builder">The <see cref="StringBuilder"/> to append to.</param>
    /// <returns><see langword="true"/>.</returns>
    [SuppressMessage("CodeQuality", "IDE0051:Remove unused private members", Justification = "Called by compiler-generated record ToString().")]
    private bool PrintMembers(StringBuilder builder)
    {
        _ = builder.Append(nameof(this.IngestionAddress)).Append(" = ").Append(this.IngestionAddress);
        _ = builder.Append(", ").Append(nameof(this.BackupIngestionAddress)).Append(" = ").Append(this.BackupIngestionAddress);
        _ = builder.Append(", ").Append(nameof(this.RtmpsIngestionAddress)).Append(" = ").Append(this.RtmpsIngestionAddress);
        _ = builder.Append(", ").Append(nameof(this.RtmpsBackupIngestionAddress)).Append(" = ").Append(this.RtmpsBackupIngestionAddress);
        _ = builder.Append(", ").Append(nameof(this.StreamName)).Append(" = ").Append(string.IsNullOrEmpty(this.StreamName) ? "[EMPTY]" : "[REDACTED]");
        return true;
    }
}
