namespace BasaltBE.Basalt.UI.Forms;

public sealed class FormValues(Dictionary<string, object> values) {
    public bool GetToggle(string key) => Get<bool>(key);
    public int GetSlider(string key) => Get<int>(key);
    public string GetDropdown(string key) => Get<string>(key);
    public string GetStepSlider(string key) => Get<string>(key);
    public string GetInput(string key) => Get<string>(key);

    T Get<T>(string key) {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!values.TryGetValue(key, out object? value) || value is not T typed)
            throw new KeyNotFoundException($"Form value '{key}' is missing or has the wrong type.");
        return typed;
    }
}
