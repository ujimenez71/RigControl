using RigControl.Core.Bindings;

namespace RigControl.Tests;

/// <summary>Descripciones en español de las acciones (pantalla Perfiles) y "desc" del perfil.</summary>
internal static class DescribeTests
{
    public static int Run()
    {
        var fails = 0;
        void Check(string action, string expected)
        {
            var got = ActionDescriber.Describe(action);
            var ok = got == expected;
            Console.WriteLine($"{(ok ? "OK  " : "FALLO")} {action,-45} -> {got}{(ok ? "" : $"   (esperado: {expected})")}");
            if (!ok) fails++;
        }

        Check("B:ELECTRICAL_BATTERY_1=1", "Batería 1: encender");
        Check("B:ELECTRICAL_ALTERNATOR_1=0", "Alternador 1: apagar");
        Check("B:ELECTRICAL_LINE_BUS_2_TO_AVIONICS_BUS_2=1", "Bus de aviónica 2: encender");
        Check("B:ENGINE_MAGNETO_1=0", "Magnetos (motor 1): OFF");
        Check("B:ENGINE_MAGNETO_1=4", "Magnetos (motor 1): START (arranque)");
        Check("B:LIGHTING_BEACON_1=1", "Luz anticolisión (beacon) 1: encender");
        Check("B:LIGHTING_NAV_0=0", "Luces de navegación: apagar");
        Check("B:AS1000_AUTOPILOT_HEADING_PFD", "Autopiloto: modo rumbo (HDG)");
        Check("K:ELEV_TRIM_DN", "Trim de profundidad: morro abajo");
        Check("K:TOGGLE_NAV_LIGHTS", "Luces de navegación: alternar");
        Check("K:TOGGLE_FUEL_VALVE_ENG1", "Combustible válvula eng1: alternar");
        Check("B:LIGHTING_PANEL_1=0.5", "Iluminación del panel 1 = 0.5");
        Check("B:FOO_BAR_2=1", "Foo bar 2: encender");
        Check("key:CTRL+SHIFT+G", "Tecla CTRL+SHIFT+G");
        Check("D:UFC_1", "DCS: UFC_1 (pulsar)");
        Check("D:HDG_KNOB INC", "DCS: HDG_KNOB, siguiente posición");
        Check("L:Mi_Var=3", "Variable local Mi_Var = 3");
        Check("Tren abajo", "Tren abajo");

        // "desc" del perfil gana a la automática
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """
            { "name": "t", "devices": { "y": "294B:1900" }, "bindings": [
              { "input": "y:b1", "gesture": "press", "action": "K:GEAR_UP", "desc": "Subir el tren" },
              { "input": "y:b2", "gesture": "press", "action": "K:GEAR_DOWN" } ] }
            """);
        var r = ProfileInspector.Inspect(path);
        var ok = r.Ok && r.Bindings[0] is { Description: "Subir el tren", CustomDescription: true }
                      && r.Bindings[1] is { Description: "Tren: bajar", CustomDescription: false };
        Console.WriteLine($"{(ok ? "OK  " : "FALLO")} \"desc\" del perfil y descripción automática en el informe");
        if (!ok) fails++;

        // Nombres de entradas del catálogo: botón, hat con flecha, zona de eje, sin nombre
        var e = new RigControl.Core.CatalogEntry { Key = "294B:1901", Alias = "Bravo", ProductName = "x",
            Inputs = new() { ["b8"] = "AP", ["hat1"] = "Hat", ["y"] = "Palanca 1" } };
        foreach (var (part, want) in new[] { ("b8", "AP"), ("hat1.up", "Hat ↑"), ("y>95", "Palanca 1 >95 %"), ("b9", null) })
        {
            var got = e.InputLabel(part);
            var good = got == want;
            Console.WriteLine($"{(good ? "OK  " : "FALLO")} entrada {part} -> {got ?? "(sin nombre)"}");
            if (!good) fails++;
        }

        // Renombrar entradas (pantalla Dispositivos): poner, cambiar, quitar, mando que aún no estaba en el catálogo
        var catPath = Path.Combine(Path.GetTempPath(), $"rigcontrol-devices-{Guid.NewGuid():N}.json");
        try
        {
            var cat = new RigControl.Core.DeviceCatalog();
            cat.Devices.Add(new RigControl.Core.CatalogEntry { Key = "3344:832E", Alias = "Colectivo a mano", ProductName = "VPC",
                Tags = ["helo"], Inputs = new() { ["b3"] = "Viejo" } });
            cat.Save(catPath);
            void Expect(string what, bool cond)
            {
                Console.WriteLine($"{(cond ? "OK  " : "FALLO")} {what}");
                if (!cond) fails++;
            }
            var r1 = RigControl.Core.DeviceCatalog.RenameInput("3344:832E", "VPC", "B12", "  Chaff  ", catPath);
            Expect("renombrar b12 (recorta y pasa a minúsculas)", r1.Inputs!["b12"] == "Chaff" && r1.Inputs["b3"] == "Viejo");
            RigControl.Core.DeviceCatalog.RenameInput("3344:832E", "VPC", "b3", "", catPath);
            RigControl.Core.DeviceCatalog.RenameInput("3344:832E", "VPC", "x", "Colectivo", catPath);
            var again = RigControl.Core.DeviceCatalog.Load(catPath).Find("3344:832E")!;
            Expect("vacío quita el nombre; alias y tags se conservan",
                !again.Inputs!.ContainsKey("b3") && again.Inputs["x"] == "Colectivo" && again.Alias == "Colectivo a mano" && again.Tags.SequenceEqual(["helo"]));
            var bravo = RigControl.Core.DeviceCatalog.RenameInput("294B:1901", "Bravo Throttle", "b9", "Flaps", catPath);
            Expect("mando nuevo: alias y nombres de fábrica + el nuevo",
                bravo.Alias == "Bravo" && bravo.Vid == "294B" && bravo.Pid == "1901" && bravo.Inputs!["b8"] == "AP" && bravo.Inputs["b9"] == "Flaps"
                && RigControl.Core.DeviceCatalog.Load(catPath).Devices.Count == 2);
            var serial = RigControl.Core.DeviceCatalog.RenameInput("1234:ABCD:SN01", "Raro", "hat1", "Trim", catPath);
            Expect("mando con número de serie", serial is { Alias: "Raro", Serial: "SN01", Pid: "ABCD" } && serial.InputLabel("hat1.up") == "Trim ↑");
            Expect("sin archivo .tmp", !File.Exists(catPath + ".tmp"));
        }
        finally { File.Delete(catPath); }
        return fails;
    }
}
