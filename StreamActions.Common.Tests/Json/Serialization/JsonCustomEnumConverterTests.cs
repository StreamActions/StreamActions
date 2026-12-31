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
/// A dummy enum to be used in <see cref="JsonCustomEnumConverterTests"/>.
/// </summary>
public enum TestCustomAttr
{
    [JsonCustomEnum("VALUE_ONE")]
    ValueOne,

    [JsonCustomEnum("another_value")]
    ValueTwo,

    NoAttributeValue
}

/// <summary>
/// A class used for serialization tests.
/// </summary>
public class TestClass
{
    [JsonConverter(typeof(JsonCustomEnumConverter<TestCustomAttr>))]
    public TestCustomAttr EnumValue { get; set; }
}

public class JsonCustomEnumConverterTests
{
    private readonly JsonCustomEnumConverter<TestCustomAttr> _converter;

    public JsonCustomEnumConverterTests() => this._converter = new JsonCustomEnumConverter<TestCustomAttr>();

    #region HandleNull

    [Fact]
    [Trait("Member", "HandleNull")]
    public void HandleNull_ReturnsTrue() => _ = this._converter.HandleNull.Should().BeTrue();

    #endregion HandleNull

    #region Convert(string)

    [Theory]
    [Trait("Member", "Convert")]
    [InlineData("VALUE_ONE", TestCustomAttr.ValueOne)]
    [InlineData("value_one", TestCustomAttr.ValueOne)] // case insensitivity
    [InlineData("another_value", TestCustomAttr.ValueTwo)]
    [InlineData("ANOTHER_VALUE", TestCustomAttr.ValueTwo)]
    [InlineData("NoAttributeValue", default(TestCustomAttr))] // No attribute string won't match Convert(string)
    [InlineData("INVALID_VALUE", default(TestCustomAttr))] // completely unmatched
    [InlineData(null, default(TestCustomAttr))]
    public void Convert_StringToEnum_ReturnsExpectedValue(string? input, TestCustomAttr expected) => _ = this._converter.Convert(input!).Should().Be(expected);

    #endregion Convert(string)

    #region Convert(T)

    [Theory]
    [Trait("Member", "Convert")]
    [InlineData(TestCustomAttr.ValueOne, "VALUE_ONE")]
    [InlineData(TestCustomAttr.ValueTwo, "another_value")]
    [InlineData(TestCustomAttr.NoAttributeValue, "NoAttributeValue")]
    public void Convert_EnumToString_ReturnsExpectedValue(TestCustomAttr input, string expected) => _ = this._converter.Convert(input).Should().Be(expected);

    #endregion Convert(T)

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
    [InlineData("{\"EnumValue\":\"VALUE_ONE\"}", TestCustomAttr.ValueOne)]
    [InlineData("{\"EnumValue\":\"another_value\"}", TestCustomAttr.ValueTwo)]
    [InlineData("{\"EnumValue\":\"ANOTHER_VALUE\"}", TestCustomAttr.ValueTwo)]
    [InlineData("{\"EnumValue\":\"NoAttributeValue\"}", default(TestCustomAttr))]
    [InlineData("{\"EnumValue\":\"UNKNOWN\"}", default(TestCustomAttr))]
    public void Read_DeserializeJson_ReturnsExpectedValue(string json, TestCustomAttr expected)
    {
        TestClass? result = JsonSerializer.Deserialize<TestClass>(json);
        _ = result.Should().NotBeNull();
        _ = result.EnumValue.Should().Be(expected);
    }

    [Fact]
    [Trait("Member", "Read")]
    public void Read_WithNullToken_ReturnsDefaultValue()
    {
        Utf8JsonReader reader = new("null"u8);
        _ = reader.Read();

        TestCustomAttr result = this._converter.Read(ref reader, typeof(TestCustomAttr), new JsonSerializerOptions());

        _ = result.Should().Be(default);
    }

    [Fact]
    [Trait("Member", "Read")]
    public void Read_WithLongStringExceedingStackBuffer_ReturnsDefaultValue()
    {
        string longValue = new('Z', 140);
        byte[] jsonUtf8Bytes = Encoding.UTF8.GetBytes($"\"{longValue}\"");
        Utf8JsonReader reader = new(jsonUtf8Bytes);
        _ = reader.Read();

        TestCustomAttr result = this._converter.Read(ref reader, typeof(TestCustomAttr), new JsonSerializerOptions());

        _ = result.Should().Be(default);
    }

    [Theory]
    [Trait("Member", "Read")]
    [InlineData("\"VALUE_", "ONE\"", TestCustomAttr.ValueOne)]
    [InlineData("\"UN", "KNOWN\"", default(TestCustomAttr))]
    public void Read_WithMultiSegmentStringSequence_ReturnsExpectedValue(string part1, string part2, TestCustomAttr expected)
    {
        ByteSegment start = new(Encoding.UTF8.GetBytes(part1));
        ByteSegment end = start.Append(Encoding.UTF8.GetBytes(part2));
        ReadOnlySequence<byte> sequence = new(start, 0, end, end.Memory.Length);
        Utf8JsonReader reader = new(sequence);
        _ = reader.Read();

        TestCustomAttr result = this._converter.Read(ref reader, typeof(TestCustomAttr), new JsonSerializerOptions());

        _ = result.Should().Be(expected);
    }

    [Fact]
    [Trait("Member", "Read")]
    public void Read_WithNumericToken_ThrowsInvalidOperationException()
    {
        Action act = () =>
        {
            Utf8JsonReader reader = new("7"u8);
            _ = reader.Read();
            _ = this._converter.Read(ref reader, typeof(TestCustomAttr), new JsonSerializerOptions());
        };

        _ = act.Should().Throw<InvalidOperationException>();
    }

    #endregion Read

    #region Write

    [Theory]
    [Trait("Member", "Write")]
    [InlineData(TestCustomAttr.ValueOne, "{\"EnumValue\":\"VALUE_ONE\"}")]
    [InlineData(TestCustomAttr.ValueTwo, "{\"EnumValue\":\"another_value\"}")]
    [InlineData(TestCustomAttr.NoAttributeValue, "{\"EnumValue\":\"NoAttributeValue\"}")]
    public void Write_SerializeJson_ReturnsExpectedJson(TestCustomAttr value, string expectedJson)
    {
        TestClass obj = new() { EnumValue = value };
        string json = JsonSerializer.Serialize(obj);
        _ = json.Should().Be(expectedJson);
    }

    [Fact]
    [Trait("Member", "Write")]
    public void Write_WithUndefinedEnumValue_WritesJsonNull()
    {
        using MemoryStream stream = new();
        using Utf8JsonWriter writer = new(stream);

        this._converter.Write(writer, (TestCustomAttr)999, new JsonSerializerOptions());
        writer.Flush();

        _ = Encoding.UTF8.GetString(stream.ToArray()).Should().Be("null");
    }

    [Fact]
    [Trait("Member", "Write")]
    public void Write_WithNullWriter_DoesNotThrow()
    {
        Action act = () => this._converter.Write(null!, TestCustomAttr.ValueOne, new JsonSerializerOptions());

        _ = act.Should().NotThrow();
    }

    #endregion Write
}
