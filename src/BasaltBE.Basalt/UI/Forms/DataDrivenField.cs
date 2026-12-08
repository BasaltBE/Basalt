namespace BasaltBE.Basalt.UI.Forms;

public sealed class DataDrivenField<T> {
    private readonly DataDrivenForm form;
    private readonly string key;

    internal DataDrivenField(DataDrivenForm form, string key) {
        this.form = form;
        this.key = key;
    }

    public T Value {
        get => form.ReadField<T>(key);
        set => form.WriteField(key, value);
    }

    public void SetVisible(bool visible) => form.SetVisible(key, visible);

    public void SetEnabled(bool enabled) => form.SetEnabled(key, enabled);
}
