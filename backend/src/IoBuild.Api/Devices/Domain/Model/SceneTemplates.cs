using System.Text.Json;

namespace IoBuild.Api.Devices.Domain.Model;

public sealed record SceneAction(string DeviceType, string Attribute, JsonElement Value);
public sealed record SceneTemplate(string Id, string Name, string Description, IReadOnlyList<SceneAction> Actions);

/// <summary>
/// EC-05 / TS10: the three predefined scenes. Hard-coded on purpose: the
/// experiment tests whether templates get adopted before building an editor.
/// </summary>
public static class SceneTemplates
{
    private static JsonElement J(object value) => JsonSerializer.SerializeToElement(value);

    public static readonly IReadOnlyList<SceneTemplate> All =
    [
        new("night", "Modo noche", "Luces al 20 % y aire acondicionado a 24 °C.",
        [
            new("SmartLight", "power", J(true)),
            new("SmartLight", "brightness", J(20)),
            new("AirConditioner", "targetTemperature", J(24))
        ]),
        new("saving", "Modo ahorro", "Luces apagadas y aire acondicionado en ventilación a 26 °C.",
        [
            new("SmartLight", "power", J(false)),
            new("AirConditioner", "mode", J("fan")),
            new("AirConditioner", "targetTemperature", J(26))
        ]),
        new("away", "Salir de casa", "Apaga luces y aire acondicionado.",
        [
            new("SmartLight", "power", J(false)),
            new("AirConditioner", "power", J(false))
        ])
    ];

    public static SceneTemplate? Find(string id) => All.FirstOrDefault(t => t.Id == id);
}
