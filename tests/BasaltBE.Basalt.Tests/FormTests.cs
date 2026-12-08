using System.Text.Json;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.UI.Forms;
using Xunit;

namespace BasaltBE.Basalt.Tests;

public sealed class FormTests {
    [Fact]
    public void CustomFormSerializesControlsAndMapsTypedResponses() {
        using MultiplayerFixture fixture = new();
        Player player = fixture.CreatePlayer();
        FormValues? values = null;
        CustomForm form = new CustomForm("Settings")
            .AddLabel("Choose your options")
            .AddToggle("Keep inventory", "keep_inventory")
            .AddSlider("Volume", "volume", min: 0, max: 100, step: 5, defaultValue: 50)
            .AddDropdown("Mode", "mode", ["Survival", "Creative"])
            .AddInput("Message", "message", placeholder: "Type here")
            .OnSubmit(response => values = response);

        using JsonDocument serialized = JsonDocument.Parse(form.Serialize());
        Assert.Equal("custom_form", serialized.RootElement.GetProperty("type").GetString());
        Assert.Equal(5, serialized.RootElement.GetProperty("content").GetArrayLength());
        using JsonDocument response = JsonDocument.Parse("[true,25,1,\"hello\"]");
        form.HandleResponse(player, response.RootElement);

        Assert.NotNull(values);
        Assert.True(values.GetToggle("keep_inventory"));
        Assert.Equal(25, values.GetSlider("volume"));
        Assert.Equal("Creative", values.GetDropdown("mode"));
        Assert.Equal("hello", values.GetInput("message"));
    }

    [Fact]
    public void SimpleAndModalFormsDispatchSelectedButton() {
        using MultiplayerFixture fixture = new();
        Player player = fixture.CreatePlayer();
        int selected = -1;
        SimpleForm simple = new SimpleForm("Menu").AddButton("Open", () => selected = 0).AddButton("Exit", () => selected = 1);
        using (JsonDocument response = JsonDocument.Parse("1")) simple.HandleResponse(player, response.RootElement);
        Assert.Equal(1, selected);

        int modal = -1;
        ModalForm confirmation = new ModalForm("Confirm", "Continue?")
            .AddButton1("Yes", () => modal = 1)
            .AddButton2("No", () => modal = 0);
        using (JsonDocument response = JsonDocument.Parse("true")) confirmation.HandleResponse(player, response.RootElement);
        Assert.Equal(1, modal);
        using (JsonDocument response = JsonDocument.Parse("false")) confirmation.HandleResponse(player, response.RootElement);
        Assert.Equal(0, modal);
    }

    [Fact]
    public void TextFormSerializesOneInputAndReturnsItsText() {
        using MultiplayerFixture fixture = new();
        Player player = fixture.CreatePlayer();
        string? input = null;
        TextForm form = new TextForm("Rename", "New name", "Name", "Steve").OnSubmit(value => input = value);
        using JsonDocument serialized = JsonDocument.Parse(form.Serialize());
        Assert.Single(serialized.RootElement.GetProperty("content").EnumerateArray());
        using JsonDocument response = JsonDocument.Parse("[\"Alex\"]");
        form.HandleResponse(player, response.RootElement);
        Assert.Equal("Alex", input);
    }
}
