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

using StreamActions.Common.Json.Serialization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StreamActions.Common.Tests.Json.Serialization;

/// <summary>
/// Performs unit testing on methods in <see cref="JsonCustomConverter{T}"/>.
/// </summary>
public sealed class JsonCustomConverterTests
{
    /// <summary>
    /// Test model for <see cref="JsonCustomConverter{T}"/> unit tests.
    /// </summary>
    private sealed class TestModel
    {
        /// <summary>
        /// Gets or sets the mapped name.
        /// </summary>
        [JsonPropertyName("custom_name")]
        public string? Name { get; set; }

        /// <summary>
        /// Gets or sets the integer property ignored when default.
        /// </summary>
        [JsonPropertyName("default_int")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int DefaultInt { get; set; }

        /// <summary>
        /// Gets or sets the boolean property ignored when default.
        /// </summary>
        [JsonPropertyName("default_bool")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool DefaultBool { get; set; }

        /// <summary>
        /// Gets or sets the string property ignored when null.
        /// </summary>
        [JsonPropertyName("nullable_text")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? NullableText { get; set; }

        /// <summary>
        /// Gets or sets the always-ignored property.
        /// </summary>
        [JsonPropertyName("always_ignored")]
        [JsonIgnore(Condition = JsonIgnoreCondition.Always)]
        public string? AlwaysIgnored { get; set; }

        /// <summary>
        /// Gets or sets the custom-handled property.
        /// </summary>
        [JsonPropertyName("custom_handled")]
        public string? CustomHandled { get; set; }

        /// <summary>
        /// Gets or sets a property explicitly never ignored during serialization.
        /// </summary>
        [JsonPropertyName("never_ignored")]
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public string? NeverIgnored { get; set; }

        /// <summary>
        /// Gets or sets a reference property ignored when default.
        /// </summary>
        [JsonPropertyName("default_ref")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public string? DefaultRef { get; set; }

        /// <summary>
        /// A public field used to exercise field reflection paths in <see cref="JsonCustomConverter{T}"/>.
        /// </summary>
        [JsonPropertyName("custom_field")]
        public string? FieldValue;

        /// <summary>
        /// A public method used to exercise non-property/non-field member branches.
        /// </summary>
        public static void SampleMethod()
        {
        }
    }

    /// <summary>
    /// Test converter implementation of <see cref="JsonCustomConverter{T}"/>.
    /// </summary>
    private sealed class TestModelConverter : JsonCustomConverter<TestModel>
    {
        /// <inheritdoc/>
        public override bool HandleNull => true;

        /// <summary>
        /// Exposes <see cref="JsonCustomConverter{T}.DefaultWrite"/> for testing.
        /// </summary>
        public void InvokeDefaultWrite(Utf8JsonWriter writer, string jsonPropertyName, object? value, JsonSerializerOptions options)
            => this.DefaultWrite(writer, jsonPropertyName, value, options);

        /// <summary>
        /// Exposes <see cref="JsonCustomConverter{T}.GetField"/> for testing.
        /// </summary>
        public object? InvokeGetField(TestModel obj, string fieldName) => this.GetField(obj, fieldName);

        /// <summary>
        /// Exposes <see cref="JsonCustomConverter{T}.GetFieldType"/> for testing.
        /// </summary>
        public Type? InvokeGetFieldType(TestModel obj, string fieldName) => this.GetFieldType(obj, fieldName);

        /// <summary>
        /// Exposes <see cref="JsonCustomConverter{T}.SetField"/> for testing.
        /// </summary>
        public void InvokeSetField(TestModel obj, string fieldName, object? value) => this.SetField(obj, fieldName, value);

        /// <summary>
        /// Exposes <see cref="JsonCustomConverter{T}.GetMember"/> for testing.
        /// </summary>
        public object? InvokeGetMember(TestModel obj, string memberName) => this.GetMember(obj, memberName);

        /// <summary>
        /// Exposes <see cref="JsonCustomConverter{T}.GetMemberType"/> for testing.
        /// </summary>
        public Type? InvokeGetMemberType(TestModel obj, string memberName) => this.GetMemberType(obj, memberName);

        /// <summary>
        /// Exposes <see cref="JsonCustomConverter{T}.SetMember"/> for testing.
        /// </summary>
        public void InvokeSetMember(TestModel obj, string memberName, object? value) => this.SetMember(obj, memberName, value);

        /// <summary>
        /// Exposes <see cref="JsonCustomConverter{T}.GetProperty"/> for testing.
        /// </summary>
        public object? InvokeGetProperty(TestModel obj, string propertyName) => this.GetProperty(obj, propertyName);

        /// <summary>
        /// Exposes <see cref="JsonCustomConverter{T}.GetPropertyType"/> for testing.
        /// </summary>
        public Type? InvokeGetPropertyType(TestModel obj, string propertyName) => this.GetPropertyType(obj, propertyName);

        /// <summary>
        /// Exposes <see cref="JsonCustomConverter{T}.SetProperty"/> for testing.
        /// </summary>
        public void InvokeSetProperty(TestModel obj, string propertyName, object? value) => this.SetProperty(obj, propertyName, value);

        /// <summary>
        /// Exposes <see cref="JsonCustomConverter{T}.ShouldSerializeProperty"/> for testing.
        /// </summary>
        public bool InvokeShouldSerializeProperty(string propertyName, string jsonPropertyName, object? value)
            => this.ShouldSerializeProperty(propertyName, jsonPropertyName, value);

        /// <inheritdoc/>
        protected override bool ShouldUseDefaultConversion(string propertyName, string jsonPropertyName)
            => propertyName != nameof(TestModel.CustomHandled);

        /// <inheritdoc/>
        protected override void Read(ref Utf8JsonReader reader, Utf8JsonReader newReader, Type typeToConvert, JsonSerializerOptions options, TestModel obj, string propertyName, string jsonPropertyName)
        {
            if (propertyName == nameof(TestModel.CustomHandled))
            {
                obj.CustomHandled = $"custom:{reader.GetString()}";
            }
        }

        /// <inheritdoc/>
        protected override void Write(Utf8JsonWriter writer, TestModel obj, JsonSerializerOptions options, string propertyName, string jsonPropertyName, object? value)
        {
            if (propertyName == nameof(TestModel.CustomHandled))
            {
                writer.WriteString(jsonPropertyName, $"written:{value}");
            }
        }
    }

    /// <summary>
    /// Minimal converter subclass that preserves the base <see cref="JsonCustomConverter{T}.ShouldUseDefaultConversion"/> behavior.
    /// </summary>
    private sealed class DefaultBehaviorConverter : JsonCustomConverter<TestModel>
    {
        /// <inheritdoc/>
        protected override void Read(ref Utf8JsonReader reader, Utf8JsonReader newReader, Type typeToConvert, JsonSerializerOptions options, TestModel obj, string propertyName, string jsonPropertyName)
        {
        }

        /// <inheritdoc/>
        protected override void Write(Utf8JsonWriter writer, TestModel obj, JsonSerializerOptions options, string propertyName, string jsonPropertyName, object? value)
        {
        }
    }

    /// <summary>
    /// Converter for a nullable value type where <see cref="Activator.CreateInstance{T}()"/> returns <see langword="null"/>.
    /// </summary>
    private sealed class NullableIntConverter : JsonCustomConverter<int?>
    {
        /// <inheritdoc/>
        protected override void Read(ref Utf8JsonReader reader, Utf8JsonReader newReader, Type typeToConvert, JsonSerializerOptions options, int? obj, string propertyName, string jsonPropertyName)
        {
        }

        /// <inheritdoc/>
        protected override void Write(Utf8JsonWriter writer, int? obj, JsonSerializerOptions options, string propertyName, string jsonPropertyName, object? value)
        {
        }
    }

    /// <summary>
    /// Cached serializer options configured with <see cref="NullableIntConverter"/>.
    /// </summary>
    private static readonly JsonSerializerOptions _nullableIntOptions = CreateNullableIntOptions();

    /// <summary>
    /// Cached serializer options configured with <see cref="DefaultBehaviorConverter"/>.
    /// </summary>
    private static readonly JsonSerializerOptions _defaultBehaviorOptions = CreateDefaultBehaviorOptions();

    /// <summary>
    /// Creates serializer options configured with <see cref="TestModelConverter"/>.
    /// </summary>
    /// <returns>Configured <see cref="JsonSerializerOptions"/>.</returns>
    private static JsonSerializerOptions CreateOptions()
    {
        JsonSerializerOptions options = new();
        options.Converters.Add(new TestModelConverter());
        return options;
    }

    /// <summary>
    /// Creates serializer options configured with <see cref="NullableIntConverter"/>.
    /// </summary>
    /// <returns>Configured <see cref="JsonSerializerOptions"/>.</returns>
    private static JsonSerializerOptions CreateNullableIntOptions()
    {
        JsonSerializerOptions options = new();
        options.Converters.Add(new NullableIntConverter());
        return options;
    }

    /// <summary>
    /// Creates serializer options configured with <see cref="DefaultBehaviorConverter"/>.
    /// </summary>
    /// <returns>Configured <see cref="JsonSerializerOptions"/>.</returns>
    private static JsonSerializerOptions CreateDefaultBehaviorOptions()
    {
        JsonSerializerOptions options = new();
        options.Converters.Add(new DefaultBehaviorConverter());
        return options;
    }

    #region Read

    [Fact]
    [Trait("Member", "Read")]
    public void Read_DeserializesMappedAndCustomProperties()
    {
        JsonSerializerOptions options = CreateOptions();
        string json = "{\"custom_name\":\"alice\",\"default_int\":42,\"default_bool\":true,\"nullable_text\":\"hello\",\"custom_handled\":\"raw\",\"custom_field\":\"field_val\",\"unknown_prop\":123}";

        TestModel? result = JsonSerializer.Deserialize<TestModel>(json, options);

        _ = result.Should().NotBeNull();
        _ = result!.Name.Should().Be("alice");
        _ = result.DefaultInt.Should().Be(42);
        _ = result.DefaultBool.Should().BeTrue();
        _ = result.NullableText.Should().Be("hello");
        _ = result.CustomHandled.Should().Be("custom:raw");
        _ = result.FieldValue.Should().Be("field_val");

        // Second read hits cached property-name mapping dictionary.
        TestModel? second = JsonSerializer.Deserialize<TestModel>("{}", options);
        _ = second.Should().NotBeNull();
        _ = second!.Name.Should().BeNull();
    }

    [Fact]
    [Trait("Member", "Read")]
    public void Read_WhenCreateInstanceReturnsNull_ThrowsArgumentNullException()
    {
        Action act = () => _ = JsonSerializer.Deserialize<int?>("{}", _nullableIntOptions);

        _ = act.Should().Throw<ArgumentNullException>().WithParameterName("obj");
    }

    [Fact]
    [Trait("Member", "Read")]
    public void Read_WithDefaultBehaviorConverter_UsesDefaultConversionForAllMembers()
    {
        TestModel? result = JsonSerializer.Deserialize<TestModel>("{\"custom_name\":\"dan\",\"custom_handled\":\"plain\"}", _defaultBehaviorOptions);

        _ = result.Should().NotBeNull();
        _ = result!.Name.Should().Be("dan");
        _ = result.CustomHandled.Should().Be("plain");
    }

    #endregion Read

    #region Write

    [Fact]
    [Trait("Member", "Write")]
    public void Write_SerializesValidJsonObjectAndAppliesIgnoreConditions()
    {
        JsonSerializerOptions options = CreateOptions();
        TestModel model = new()
        {
            Name = "bob",
            DefaultInt = 0,
            DefaultBool = false,
            NullableText = null,
            AlwaysIgnored = "secret",
            CustomHandled = "val",
            NeverIgnored = "kept",
            DefaultRef = null,
            FieldValue = "serialized_field",
        };

        string json = JsonSerializer.Serialize(model, options);
        using JsonDocument doc = JsonDocument.Parse(json);

        _ = doc.RootElement.ValueKind.Should().Be(JsonValueKind.Object);
        _ = doc.RootElement.GetProperty("custom_name").GetString().Should().Be("bob");
        _ = doc.RootElement.TryGetProperty("default_int", out _).Should().BeFalse();
        _ = doc.RootElement.TryGetProperty("default_bool", out _).Should().BeFalse();
        _ = doc.RootElement.TryGetProperty("nullable_text", out _).Should().BeFalse();
        _ = doc.RootElement.TryGetProperty("always_ignored", out _).Should().BeFalse();
        _ = doc.RootElement.TryGetProperty("default_ref", out _).Should().BeFalse();
        _ = doc.RootElement.GetProperty("never_ignored").GetString().Should().Be("kept");
        _ = doc.RootElement.GetProperty("custom_field").GetString().Should().Be("serialized_field");
        _ = doc.RootElement.GetProperty("custom_handled").GetString().Should().Be("written:val");
    }

    [Fact]
    [Trait("Member", "Write")]
    public void Write_SerializesNonDefaultValueTypes()
    {
        JsonSerializerOptions options = CreateOptions();
        TestModel model = new()
        {
            Name = "carol",
            DefaultInt = 7,
            DefaultBool = true,
            NullableText = "present",
            DefaultRef = "non_null",
            CustomHandled = "ok",
        };

        string json = JsonSerializer.Serialize(model, options);
        using JsonDocument doc = JsonDocument.Parse(json);

        _ = doc.RootElement.GetProperty("default_int").GetInt32().Should().Be(7);
        _ = doc.RootElement.GetProperty("default_bool").GetBoolean().Should().BeTrue();
        _ = doc.RootElement.GetProperty("nullable_text").GetString().Should().Be("present");
        _ = doc.RootElement.GetProperty("default_ref").GetString().Should().Be("non_null");

        // Second write hits cached property-name mapping dictionary.
        string secondJson = JsonSerializer.Serialize(model, options);
        _ = secondJson.Should().Be(json);
    }

    [Fact]
    [Trait("Member", "Write")]
    public void Write_WhenValueIsNull_WritesJsonNull()
    {
        JsonSerializerOptions options = CreateOptions();
        TestModel? model = null;

        string json = JsonSerializer.Serialize(model, options);

        _ = json.Should().Be("null");
    }

    [Fact]
    [Trait("Member", "Write")]
    public void Write_WhenWriterIsNull_DoesNotThrow()
    {
        TestModelConverter converter = new();
        JsonSerializerOptions options = new();

        Action write = () => converter.Write(null!, new TestModel(), options);
        Action defaultWrite = () => converter.InvokeDefaultWrite(null!, "custom_name", "alice", options);

        _ = write.Should().NotThrow();
        _ = defaultWrite.Should().NotThrow();
    }

    #endregion Write

    #region MemberHelpers

    [Fact]
    [Trait("Member", "GetField")]
    public void MemberHelpers_HandleFieldsPropertiesMethodsMissingMembersAndNullInstances()
    {
        TestModelConverter converter = new();
        TestModel model = new() { Name = "initial", FieldValue = "field_initial" };

        converter.InvokeSetField(model, nameof(TestModel.FieldValue), "field_updated");
        _ = converter.InvokeGetField(model, nameof(TestModel.FieldValue)).Should().Be("field_updated");
        _ = converter.InvokeGetFieldType(model, nameof(TestModel.FieldValue)).Should().Be<string>();
        _ = converter.InvokeGetField(null!, nameof(TestModel.FieldValue)).Should().BeNull();
        _ = converter.InvokeGetFieldType(null!, nameof(TestModel.FieldValue)).Should().BeNull();
        _ = converter.InvokeGetField(model, "MissingField").Should().BeNull();
        _ = converter.InvokeGetFieldType(model, "MissingField").Should().BeNull();
        converter.InvokeSetField(null!, nameof(TestModel.FieldValue), "ignored");
        converter.InvokeSetField(model, "MissingField", "ignored");

        converter.InvokeSetProperty(model, nameof(TestModel.Name), "updated");
        _ = converter.InvokeGetProperty(model, nameof(TestModel.Name)).Should().Be("updated");
        _ = converter.InvokeGetPropertyType(model, nameof(TestModel.Name)).Should().Be<string>();
        _ = converter.InvokeGetProperty(null!, nameof(TestModel.Name)).Should().BeNull();
        _ = converter.InvokeGetPropertyType(null!, nameof(TestModel.Name)).Should().BeNull();
        _ = converter.InvokeGetProperty(model, "MissingProperty").Should().BeNull();
        _ = converter.InvokeGetPropertyType(model, "MissingProperty").Should().BeNull();
        converter.InvokeSetProperty(null!, nameof(TestModel.Name), "ignored");
        converter.InvokeSetProperty(model, "MissingProperty", "ignored");

        converter.InvokeSetMember(model, nameof(TestModel.FieldValue), "member_field");
        converter.InvokeSetMember(model, nameof(TestModel.Name), "member_prop");
        converter.InvokeSetMember(model, nameof(TestModel.SampleMethod), "ignored");
        converter.InvokeSetMember(model, "MissingMember", "ignored");
        converter.InvokeSetMember(null!, nameof(TestModel.Name), "ignored");

        _ = converter.InvokeGetMember(model, nameof(TestModel.FieldValue)).Should().Be("member_field");
        _ = converter.InvokeGetMember(model, nameof(TestModel.Name)).Should().Be("member_prop");
        _ = converter.InvokeGetMember(model, nameof(TestModel.SampleMethod)).Should().BeNull();
        _ = converter.InvokeGetMember(model, "MissingMember").Should().BeNull();
        _ = converter.InvokeGetMember(null!, nameof(TestModel.Name)).Should().BeNull();

        _ = converter.InvokeGetMemberType(model, nameof(TestModel.FieldValue)).Should().Be<string>();
        _ = converter.InvokeGetMemberType(model, nameof(TestModel.Name)).Should().Be<string>();
        _ = converter.InvokeGetMemberType(model, nameof(TestModel.SampleMethod)).Should().BeNull();
        _ = converter.InvokeGetMemberType(model, "MissingMember").Should().BeNull();
        _ = converter.InvokeGetMemberType(null!, nameof(TestModel.Name)).Should().BeNull();

        _ = converter.InvokeShouldSerializeProperty("MissingMember", "missing", null).Should().BeFalse();
    }

    #endregion MemberHelpers
}
