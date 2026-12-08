using System.Text.Json;
using BasaltBE.Basalt.Entities;

namespace BasaltBE.Basalt.UI.Forms;

public sealed class CustomForm(string title) : Form(title) {
    readonly List<FormField> fields = [];
    Action<Player, FormValues>? submitted;

    public CustomForm AddLabel(string text) => AddField(new FormField("label", text));

    public CustomForm AddToggle(string text, string key, bool defaultValue = false) =>
        AddField(new FormField("toggle", text, key, defaultValue: defaultValue));

    public CustomForm AddSlider(string text, string key, int min, int max, int step = 1, int? defaultValue = null) {
        int initialValue = defaultValue ?? min;
        if (max <= min || step <= 0 || initialValue < min || initialValue > max || (initialValue - min) % step != 0)
            throw new ArgumentOutOfRangeException(nameof(max), "Slider bounds, step, or default value are invalid.");
        return AddField(new FormField("slider", text, key, min, max, step, initialValue));
    }

    public CustomForm AddDropdown(string text, string key, string[] options, int defaultIndex = 0) {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Length == 0 || defaultIndex < 0 || defaultIndex >= options.Length)
            throw new ArgumentOutOfRangeException(nameof(defaultIndex), "Dropdown options or default index are invalid.");
        return AddField(new FormField("dropdown", text, key, options: [.. options], defaultValue: defaultIndex));
    }

    public CustomForm AddStepSlider(string text, string key, string[] options, int defaultIndex = 0) {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Length == 0 || defaultIndex < 0 || defaultIndex >= options.Length)
            throw new ArgumentOutOfRangeException(nameof(defaultIndex), "Step slider options or default index are invalid.");
        return AddField(new FormField("step_slider", text, key, options: [.. options], defaultValue: defaultIndex));
    }

    public CustomForm AddInput(string text, string key, string placeholder = "", string defaultValue = "") =>
        AddField(new FormField("input", text, key, placeholder: placeholder, defaultValue: defaultValue));

    public CustomForm OnSubmit(Action<FormValues> callback) {
        ArgumentNullException.ThrowIfNull(callback);
        submitted = (_, values) => callback(values);
        return this;
    }

    public CustomForm OnSubmit(Action<Player, FormValues> callback) {
        submitted = callback ?? throw new ArgumentNullException(nameof(callback));
        return this;
    }

    public override string Serialize() => JsonSerializer.Serialize(new {
        type = "custom_form",
        title = Title,
        content = fields.Select(field => field.CreateJson()).ToArray()
    });

    internal override void HandleResponse(Player player, JsonElement response) {
        int valueCount = fields.Count(static field => field.Key is not null);
        if (response.ValueKind != JsonValueKind.Array || response.GetArrayLength() != valueCount)
            throw new InvalidDataException("Custom form response does not match its fields.");

        Dictionary<string, object> values = new(StringComparer.Ordinal);
        int responseIndex = 0;
        foreach (FormField field in fields) {
            if (field.Key is null) continue;
            JsonElement value = response[responseIndex++];

            object parsed = field.Type switch {
                "toggle" when value.ValueKind is JsonValueKind.True or JsonValueKind.False => value.GetBoolean(),
                "slider" when value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int slider) &&
                    slider >= field.Min && slider <= field.Max && (slider - field.Min) % field.Step == 0 => slider,
                ("dropdown" or "step_slider") when value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int option) &&
                    option >= 0 && option < field.Options!.Length => field.Options[option],
                "input" when value.ValueKind == JsonValueKind.String && value.GetString() is { Length: <= 4096 } input => input,
                _ => throw new InvalidDataException($"Custom form response for '{field.Key}' is invalid.")
            };
            values.Add(field.Key, parsed);
        }

        submitted?.Invoke(player, new FormValues(values));
    }

    CustomForm AddField(FormField field) {
        ArgumentException.ThrowIfNullOrWhiteSpace(field.Text);
        if (field.Key is not null) ArgumentException.ThrowIfNullOrWhiteSpace(field.Key);
        if (field.Key is not null && (field.Key.Length > 64 || fields.Any(existing => existing.Key == field.Key)))
            throw new ArgumentException($"Form field key '{field.Key}' is invalid or already used.", nameof(field));
        fields.Add(field);
        return this;
    }

    sealed class FormField {
        public readonly string Type;
        public readonly string Text;
        public readonly string? Key;
        public readonly int Min;
        public readonly int Max;
        public readonly int Step;
        public readonly object? DefaultValue;
        public readonly string Placeholder;
        public readonly string[]? Options;

        public FormField(string type, string text, string? key = null, int min = 0, int max = 0, int step = 1,
            object? defaultValue = null, string placeholder = "", string[]? options = null) {
            Type = type;
            Text = text;
            Key = key;
            Min = min;
            Max = max;
            Step = step;
            DefaultValue = defaultValue;
            Placeholder = placeholder;
            Options = options;
        }

        public Dictionary<string, object?> CreateJson() {
            Dictionary<string, object?> json = new(StringComparer.Ordinal) { ["type"] = Type, ["text"] = Text };
            switch (Type) {
                case "toggle": json["default"] = DefaultValue ?? false; break;
                case "slider":
                    json["min"] = Min;
                    json["max"] = Max;
                    json["step"] = Step;
                    json["default"] = DefaultValue ?? Min;
                    break;
                case "dropdown":
                    json["options"] = Options;
                    json["default"] = DefaultValue ?? 0;
                    break;
                case "step_slider":
                    json["steps"] = Options;
                    json["default"] = DefaultValue ?? 0;
                    break;
                case "input":
                    json["placeholder"] = Placeholder;
                    json["default"] = DefaultValue ?? string.Empty;
                    break;
            }
            return json;
        }
    }
}
