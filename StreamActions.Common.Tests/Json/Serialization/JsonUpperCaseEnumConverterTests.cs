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

using StreamActions.Common.Json.Serialization;
using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Common.Tests.Json.Serialization;

/// <summary>
/// Performs unit testing on methods in <see cref="JsonUpperCaseEnumConverter{T}"/>.
/// </summary>
public class JsonUpperCaseEnumConverterTests
{
    public enum TestEnumValue
    {
        FirstValue,
        SecondValue
    }

    private sealed class TestClass
    {
        [JsonConverter(typeof(JsonUpperCaseEnumConverter<TestEnumValue>))]
        public TestEnumValue EnumValue { get; set; }
    }

    #region HandleNull

    [Fact]
    [Trait("Member", "HandleNull")]
    public void HandleNull_ReturnsTrue()
    {
        // Arrange
        JsonUpperCaseEnumConverter<TestEnumValue> converter = new();

        // Act & Assert
        _ = converter.HandleNull.Should().BeTrue();
    }

    #endregion HandleNull

    #region Write

    [Theory]
    [Trait("Member", "Write")]
    [InlineData(TestEnumValue.FirstValue, "{\"EnumValue\":\"FIRSTVALUE\"}")]
    [InlineData(TestEnumValue.SecondValue, "{\"EnumValue\":\"SECONDVALUE\"}")]
    public void Write_WithValidEnum_WritesUpperCasedString(TestEnumValue enumValue, string expectedJson)
    {
        // Arrange
        TestClass testObject = new() { EnumValue = enumValue };

        // Act
        string json = JsonSerializer.Serialize(testObject);

        // Assert
        _ = json.Should().Be(expectedJson);
    }

    [Fact]
    [Trait("Member", "Write")]
    public void Write_WithUndefinedEnumValue_WritesJsonNull()
    {
        JsonUpperCaseEnumConverter<TestEnumValue> converter = new();
        using MemoryStream stream = new();
        using Utf8JsonWriter writer = new(stream);

        converter.Write(writer, (TestEnumValue)999, new JsonSerializerOptions());
        writer.Flush();

        _ = Encoding.UTF8.GetString(stream.ToArray()).Should().Be("null");
    }

    [Fact]
    [Trait("Member", "Write")]
    public void Write_WithNullWriter_DoesNotThrow()
    {
        JsonUpperCaseEnumConverter<TestEnumValue> converter = new();

        Action act = () => converter.Write(null!, TestEnumValue.FirstValue, new JsonSerializerOptions());

        _ = act.Should().NotThrow();
    }

    #endregion Write

    #region Read

    /// <summary>
    /// Simple <see cref="ReadOnlySequenceSegment{T}"/> node for constructing multi-segment UTF-8 JSON payloads.
    /// </summary>
    private sealed class ByteSegment : ReadOnlySequenceSegment<byte>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ByteSegment"/> class.
        /// </summary>
        /// <param name="memory">The segment memory buffer.</param>
        public ByteSegment(ReadOnlyMemory<byte> memory) => this.Memory = memory;

        /// <summary>
        /// Appends a new segment after the current node.
        /// </summary>
        /// <param name="memory">The memory buffer for the appended node.</param>
        /// <returns>The newly appended segment.</returns>
        public ByteSegment Append(ReadOnlyMemory<byte> memory)
        {
            ByteSegment next = new(memory) { RunningIndex = this.RunningIndex + this.Memory.Length };
            this.Next = next;
            return next;
        }
    }

    [Theory]
    [Trait("Member", "Read")]
    [InlineData("{\"EnumValue\":\"FIRSTVALUE\"}", TestEnumValue.FirstValue)]
    [InlineData("{\"EnumValue\":\"SECONDVALUE\"}", TestEnumValue.SecondValue)]
    public void Read_WithValidUpperCasedString_ReturnsCorrectEnum(string json, TestEnumValue expectedEnum)
    {
        // Act
        TestClass? result = JsonSerializer.Deserialize<TestClass>(json);

        // Assert
        _ = result.Should().NotBeNull();
        _ = result.EnumValue.Should().Be(expectedEnum);
    }

    [Theory]
    [Trait("Member", "Read")]
    [InlineData("{\"EnumValue\":\"FirstValue\"}", TestEnumValue.FirstValue)]
    [InlineData("{\"EnumValue\":\"secondvalue\"}", TestEnumValue.SecondValue)]
    public void Read_WithValidMixedCaseString_ReturnsCorrectEnum(string json, TestEnumValue expectedEnum)
    {
        // Act
        TestClass? result = JsonSerializer.Deserialize<TestClass>(json);

        // Assert
        _ = result.Should().NotBeNull();
        _ = result.EnumValue.Should().Be(expectedEnum);
    }

    [Theory]
    [Trait("Member", "Read")]
    [InlineData("{\"EnumValue\":\"INVALID\"}")]
    [InlineData("{\"EnumValue\":\"\"}")]
    public void Read_WithInvalidString_ReturnsDefaultEnum(string json)
    {
        // Act
        TestClass? result = JsonSerializer.Deserialize<TestClass>(json);

        // Assert
        _ = result.Should().NotBeNull();
        _ = result.EnumValue.Should().Be(default);
    }

    [Fact]
    [Trait("Member", "Read")]
    public void Read_WithNullToken_ReturnsDefaultEnum()
    {
        JsonUpperCaseEnumConverter<TestEnumValue> converter = new();
        Utf8JsonReader reader = new("null"u8);
        _ = reader.Read();

        TestEnumValue result = converter.Read(ref reader, typeof(TestEnumValue), new JsonSerializerOptions());

        _ = result.Should().Be(default);
    }

    [Fact]
    [Trait("Member", "Read")]
    public void Read_WithLongStringExceedingStackBuffer_ReturnsDefaultEnum()
    {
        JsonUpperCaseEnumConverter<TestEnumValue> converter = new();
        string longValue = new('X', 140);
        byte[] jsonUtf8Bytes = Encoding.UTF8.GetBytes($"\"{longValue}\"");
        Utf8JsonReader reader = new(jsonUtf8Bytes);
        _ = reader.Read();

        TestEnumValue result = converter.Read(ref reader, typeof(TestEnumValue), new JsonSerializerOptions());

        _ = result.Should().Be(default);
    }

    [Theory]
    [Trait("Member", "Read")]
    [InlineData("\"SECOND", "VALUE\"", TestEnumValue.SecondValue)]
    [InlineData("\"UNK", "NOWN\"", default(TestEnumValue))]
    public void Read_WithMultiSegmentStringSequence_ReturnsExpectedEnum(string part1, string part2, TestEnumValue expected)
    {
        JsonUpperCaseEnumConverter<TestEnumValue> converter = new();
        ByteSegment start = new(Encoding.UTF8.GetBytes(part1));
        ByteSegment end = start.Append(Encoding.UTF8.GetBytes(part2));
        ReadOnlySequence<byte> sequence = new(start, 0, end, end.Memory.Length);
        Utf8JsonReader reader = new(sequence);
        _ = reader.Read();

        TestEnumValue result = converter.Read(ref reader, typeof(TestEnumValue), new JsonSerializerOptions());

        _ = result.Should().Be(expected);
    }

    [Fact]
    [Trait("Member", "Read")]
    public void Read_WithNumericToken_ThrowsInvalidOperationException()
    {
        JsonUpperCaseEnumConverter<TestEnumValue> converter = new();
        Action act = () =>
        {
            Utf8JsonReader reader = new("42"u8);
            _ = reader.Read();
            _ = converter.Read(ref reader, typeof(TestEnumValue), new JsonSerializerOptions());
        };

        _ = act.Should().Throw<InvalidOperationException>();
    }

    #endregion Read
}
