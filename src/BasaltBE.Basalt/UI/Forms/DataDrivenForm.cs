using System.Globalization;
using System.Text;
using BasaltBE.Basalt.Entities;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.UI.Forms;

public sealed class DataDrivenForm {
    private const int MaximumControls = 128;
    private readonly Dictionary<string, object?> layout = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Field> fields = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Field> paths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Control> controls = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object?> close = new(StringComparer.Ordinal) {
        ["label"] = "Close", ["visible"] = true, ["button_visible"] = true, ["onClick"] = 0L
    };
    private string title;
    private FormManager? manager;

    public DataDrivenForm(string title) {
        ValidateText(title);
        this.title = title;
    }

    public DataDrivenForm AddLabel(string text) => AddText("label_visible", text);
    public DataDrivenForm AddLabel(string text, string key) => AddText("label_visible", text, key);
    public DataDrivenForm AddHeader(string text) => AddText("header_visible", text);
    public DataDrivenForm AddHeader(string text, string key) => AddText("header_visible", text, key);
    public DataDrivenForm AddDivider() => AddControl("divider_visible");
    public DataDrivenForm AddSpacer() => AddControl("spacer_visible");

    public DataDrivenForm AddButton(string label, Action<Player> clicked) => AddButton(label, clicked, null);

    public DataDrivenForm AddButton(
        string label, Action<Player> clicked, string? key, string? iconPath = null, string? iconPack = null
    ) {
        ArgumentNullException.ThrowIfNull(clicked);
        ValidateText(label);
        if (iconPath is not null) {
            ArgumentException.ThrowIfNullOrWhiteSpace(iconPath);
            ValidateText(iconPath);
        }
        if (iconPack is not null) {
            ArgumentException.ThrowIfNullOrWhiteSpace(iconPack);
            ArgumentException.ThrowIfNullOrWhiteSpace(iconPath);
            ValidateText(iconPack);
        }

        Dictionary<string, object?> node = AddNode("button_visible", key);
        node["label"] = label;
        node["onClick"] = 0L;
        if (iconPath is not null) node["image_src"] = iconPath;
        if (iconPack is not null) node["image_pack_id"] = iconPack;
        string path = FormattableString.Invariant($"layout[{layout.Count - 1}].onClick");
        paths.Add(path, new Field(path, node, "onClick", 1, int.MaxValue, 1, null, clicked));
        return this;
    }

    public DataDrivenForm AddToggle(string label, string key, bool value = false, Action<Player, bool>? changed = null) =>
        AddField("toggle_visible", label, key, "toggled", value, changed is null ? null : (player, data) => changed(player, (bool)data));

    public DataDrivenForm AddInput(string label, string key, string value = "", Action<Player, string>? changed = null) {
        ValidateText(value);
        return AddField("textfield_visible", label, key, "text", value, changed is null ? null : (player, data) => changed(player, (string)data));
    }

    public DataDrivenForm AddSlider(string label, string key, int min, int max, int value, int step = 1, Action<Player, int>? changed = null) {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, min);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(step);
        if (value < min || value > max || ((long)value - min) % step != 0)
            throw new ArgumentOutOfRangeException(nameof(value));

        AddField("slider_visible", label, key, "value", (long)value,
            changed is null ? null : (player, data) => changed(player, (int)(long)data), min, max, step);
        Field field = fields[key];
        field.Node["minValue"] = (long)min;
        field.Node["maxValue"] = (long)max;
        field.Node["step"] = (long)step;
        return this;
    }

    public DataDrivenForm AddDropdown(string label, string key, IReadOnlyList<string> options, int selected = 0, Action<Player, int>? changed = null) {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Count is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(options));
        ArgumentOutOfRangeException.ThrowIfNegative(selected);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(selected, options.Count);

        Dictionary<string, object?> items = new(StringComparer.Ordinal) { ["length"] = (long)options.Count };
        for (int index = 0; index < options.Count; index++) {
            ValidateText(options[index]);
            items.Add(index.ToString(CultureInfo.InvariantCulture), new Dictionary<string, object?> {
                ["label"] = options[index], ["description"] = "", ["value"] = (long)index
            });
        }

        AddField("dropdown_visible", label, key, "value", (long)selected,
            changed is null ? null : (player, data) => changed(player, (int)(long)data), 0, options.Count - 1);
        fields[key].Node["items"] = items;
        return this;
    }

    public DataDrivenForm SetCloseButton(string label) {
        ValidateText(label);
        manager?.CheckOwnership();
        if (!Equals(close["label"], label)) {
            close["label"] = label;
            manager?.Update("closeButton.label", label);
        }
        return this;
    }

    public void SetTitle(string value) {
        ValidateText(value);
        manager?.CheckOwnership();
        if (title == value) return;

        title = value;
        manager?.Update("title", value);
    }

    public bool GetToggle(string key) => (bool)fields[key].Value;
    public string GetInput(string key) => (string)fields[key].Value;
    public int GetNumber(string key) => checked((int)(long)fields[key].Value);

    public void SetValue(string key, bool value) => SetFieldValue(key, value);
    public void SetValue(string key, int value) => SetFieldValue(key, (long)value);
    public void SetValue(string key, string value) {
        ValidateText(value);
        SetFieldValue(key, value);
    }

    public bool Close() => manager?.Close(this) ?? false;

    public DataDrivenField<T> GetField<T>(string key) {
        _ = ReadField<T>(key);
        return new(this, key);
    }

    internal T ReadField<T>(string key) {
        object value = fields[key].Value;
        if (typeof(T) == typeof(int) && value is long number) return (T)(object)checked((int)number);
        if (value is T typed && typeof(T) == value.GetType() && value is not long) return typed;

        throw new ArgumentException($"Field '{key}' does not use {typeof(T).Name} values.", nameof(key));
    }

    internal void WriteField<T>(string key, T value) {
        switch (value) {
            case bool flag: SetValue(key, flag); break;
            case int number: SetValue(key, number); break;
            case string text: SetValue(key, text); break;
            default: throw new ArgumentException("Invalid form field value.", nameof(value));
        }
    }

    public DataDrivenForm Configure(string key, DataDrivenControlOptions options) {
        Control control = controls[key];
        if (options.Tooltip is { } tooltip) {
            ValidateText(tooltip);
            if (control.Visibility is "label_visible" or "header_visible")
                throw new ArgumentException("Text controls do not support tooltips.", nameof(options));
        }
        if (options.Description is { } description) {
            ValidateText(description);
            if (!fields.ContainsKey(key))
                throw new ArgumentException("Only input controls support descriptions.", nameof(options));
        }

        SetVisible(key, !options.Hidden);
        SetEnabled(key, !options.Disabled);
        if (options.Tooltip is { } tip) UpdateControl(control, "tooltip", tip);
        if (options.Description is { } detail) UpdateControl(control, "description", detail);
        return this;
    }

    public void SetVisible(string key, bool visible) {
        Control control = controls[key];
        UpdateControl(control, "visible", visible);
        UpdateControl(control, control.Visibility, visible);
    }

    public void SetEnabled(string key, bool enabled) => UpdateControl(controls[key], "disabled", !enabled);

    public void SetText(string key, string text) {
        ValidateText(text);
        Control control = controls[key];
        UpdateControl(control, control.Node.ContainsKey("text") && !fields.ContainsKey(key) ? "text" : "label", text);
    }

    private void UpdateControl(Control control, string property, object value) {
        manager?.CheckOwnership();
        if (control.Node.TryGetValue(property, out object? current) && Equals(current, value)) return;

        control.Node[property] = value;
        manager?.Update(control.Path + "." + property, value);
    }

    internal void Attach(FormManager owner) {
        if (manager is not null) throw new InvalidOperationException("This form is already open.");
        foreach (Field field in paths.Values) {
            if (field.Clicked is not null) field.Value = 0L;
        }
        manager = owner;
    }

    internal void Detach() => manager = null;

    internal Dictionary<string, object?> Snapshot() => new() {
        ["title"] = title,
        ["layout"] = new Dictionary<string, object?>(layout) { ["length"] = (long)layout.Count },
        ["closeButton"] = close
    };

    internal void Receive(Player player, string path, DataStoreUpdate update, FormManager owner) {
        if (path == "closeButton.onClick") {
            if (update.Value.Value is double count && count == 1 && owner.Accept(path, update)) Close();
            return;
        }

        if (!paths.TryGetValue(path, out Field? field)) return;
        if (update.Value.Value is not { } value) return;
        if (value is double number && number >= int.MinValue && number <= int.MaxValue && number == Math.Truncate(number))
            value = (long)number;

        if (field.Node["disabled"] is true || field.Node["visible"] is false) {
            if (owner.Accept(path, update)) owner.Update(path, field.Value);
            return;
        }

        if (field.Clicked is { } clicked) {
            if (value is long click && click == (long)field.Value + 1 && owner.Accept(path, update)) {
                field.Value = click;
                clicked(player);
            }
            return;
        }

        if (!owner.Accept(path, update)) return;
        if (!field.Valid(value)) {
            owner.Update(path, field.Value);
            return;
        }

        if (Equals(field.Value, value)) return;
        field.Value = value;
        field.Changed?.Invoke(player, value);
    }

    private void SetFieldValue(string key, object value) {
        manager?.CheckOwnership();
        Field field = fields[key];
        if (!field.Valid(value)) throw new ArgumentException("Value does not match the form field.", nameof(value));
        if (Equals(field.Value, value)) return;

        field.Value = value;
        manager?.Update(field.Path, value);
    }

    private DataDrivenForm AddField(
        string visibility, string label, string key, string property, object value, Action<Player, object>? changed,
        int min = int.MinValue, int max = int.MaxValue, int step = 1
    ) {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ValidateText(label);
        if (fields.ContainsKey(key)) throw new ArgumentException("Duplicate form field key.", nameof(key));

        Dictionary<string, object?> node = AddNode(visibility, key);
        node["label"] = label;
        node["description"] = "";
        node[property] = value;

        string path = FormattableString.Invariant($"layout[{layout.Count - 1}].{property}");
        Field field = new(path, node, property, min, max, step, changed, null);
        fields.Add(key, field);
        paths.Add(path, field);
        return this;
    }

    private DataDrivenForm AddText(string visibility, string text, string? key = null) {
        ValidateText(text);
        AddNode(visibility, key)["text"] = text;
        return this;
    }

    private DataDrivenForm AddControl(string visibility) {
        AddNode(visibility);
        return this;
    }

    private Dictionary<string, object?> AddNode(string visibility, string? key = null) {
        if (manager is not null) throw new InvalidOperationException("Close the form before changing its layout.");
        if (layout.Count >= MaximumControls) throw new InvalidOperationException("The form has too many controls.");
        if (key is not null) {
            ArgumentException.ThrowIfNullOrEmpty(key);
            if (controls.ContainsKey(key)) throw new ArgumentException("Duplicate form control key.", nameof(key));
        }

        Dictionary<string, object?> node = new(StringComparer.Ordinal) {
            ["visible"] = true, ["disabled"] = false, [visibility] = true
        };
        int index = layout.Count;
        layout.Add(index.ToString(CultureInfo.InvariantCulture), node);
        if (key is not null) controls.Add(key, new(FormattableString.Invariant($"layout[{index}]"), visibility, node));
        return node;
    }

    private static void ValidateText(string text) {
        ArgumentNullException.ThrowIfNull(text);
        if (Encoding.UTF8.GetByteCount(text) > 5000) throw new ArgumentException("Form text exceeds the size limit.", nameof(text));
    }

    private readonly record struct Control(string Path, string Visibility, Dictionary<string, object?> Node);

    private sealed class Field(
        string path, Dictionary<string, object?> node, string property, int min, int max, int step,
        Action<Player, object>? changed, Action<Player>? clicked
    ) {
        internal readonly string Path = path;
        internal readonly Dictionary<string, object?> Node = node;
        internal readonly Action<Player, object>? Changed = changed;
        internal readonly Action<Player>? Clicked = clicked;

        internal object Value {
            get => Node[property]!;
            set => Node[property] = value;
        }

        internal bool Valid(object value) => Value switch {
            bool => value is bool,
            string => value is string,
            long => value is long n && n >= min && n <= max && (n - min) % step == 0,
            _ => false
        };
    }
}
