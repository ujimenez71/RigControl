using RigControl.Core;
using RigControl.Core.Bindings;
using RigControl.Core.Sheets;

namespace RigControl.Tests;

/// <summary>Hoja de mandos: qué entradas salen, en qué orden y cómo se juntan las filas (sin fotos).</summary>
internal static class SheetTests
{
    public static int Run()
    {
        var fails = 0;
        void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "OK  " : "FALLO")} {what}"); if (!ok) fails++; }

        var catalog = new DeviceCatalog
        {
            Devices =
            [
                new CatalogEntry { Key = "FFF1:0001:XYZ", Alias = "Palanca", ProductName = "Palanca de prueba", Vid = "FFF1", Pid = "0001",
                                   Inputs = new() { ["b28"] = "Foco arriba", ["hat1"] = "Trim" } },
            ],
        };
        var file = ProfileFile.Parse("""
            {"name":"Hoja","sim":"msfs","aircraft":["c172"],
             "devices":{"p":"FFF1:0001"},
             "layers":{"shift":{"input":"p:b5"}},
             "bindings":[
               {"input":"p:b28","gesture":"press","action":"K:TOGGLE_NAV_LIGHTS","desc":"Foco <ON>"},
               {"input":"p:b28","gesture":"release","action":"K:TOGGLE_BEACON_LIGHTS","desc":"Foco Off"},
               {"input":"p:b10","gesture":"short","action":"K:AP_MASTER","desc":"AP"},
               {"input":"p:b10","gesture":"short","when":{"layer":"shift"},"action":"K:AUTOPILOT_OFF","desc":"AP off"},
               {"input":"p:hat1.down","gesture":"press","action":"K:ELEV_TRIM_DN","desc":"Trim abajo"},
               {"input":"p:hat1.up","gesture":"press","action":"K:ELEV_TRIM_UP","desc":"Trim arriba"},
               {"input":"p:y>95","gesture":"press","action":"K:FLAPS_UP","desc":"Flaps arriba"},
               {"sequence":["p:b2","p:b3"],"action":"K:PARKING_BRAKES","desc":"Freno"}]}
            """);
        var (_, devices) = ProfileSheet.Collect(file, "hoja.json", catalog);
        Check(devices.Count == 1 && devices[0].Name == "Palanca (Palanca de prueba)", "un mando, con su nombre del catálogo");
        var inputs = devices[0].Inputs;
        var parts = string.Join(",", inputs.Select(i => i.Part));
        Check(parts == "b2,b3,b5,b10,b28,hat1.up,hat1.down,y>95", $"orden natural: botones, hats (arriba antes que abajo), ejes ({parts})");
        Check(inputs.Select(i => i.Number).SequenceEqual(Enumerable.Range(1, inputs.Count)), "números seguidos desde 1");
        var b28 = inputs.First(i => i.Part == "b28");
        Check(b28.Rows.Count == 1 && b28.Rows[0].Release == "Foco Off", "pulsar + soltar en una sola fila");
        Check(b28.Label == "Foco arriba (b28)", $"nombre de la entrada del catálogo ({b28.Label})");
        Check(inputs.First(i => i.Part == "hat1.up").Label.StartsWith("Trim ↑"), "hats con el nombre del hat y la flecha");
        var b10 = inputs.First(i => i.Part == "b10");
        Check(b10.Rows.Count == 2 && b10.Rows.Any(r => r.Condition.Length > 0 && r.Release is null), "condicionados en filas aparte");
        Check(inputs.First(i => i.Part == "b5").Rows[0].Description.Contains("capa shift"), "modificador de una capa: también sale");
        Check(inputs.First(i => i.Part == "b3").Rows[0].Gesture == "secuencia, paso 2 de 2", "secuencia: cada paso en su entrada");
        Check(inputs.All(i => i.Position is null) && devices[0].ImagePath is null, "sin foto: sin posiciones");

        var html = ProfileSheet.BuildHtml(file, "hoja.json", catalog);
        Check(html.Contains("Foco &lt;ON&gt;") && !html.Contains("Foco <ON>"), "HTML: texto escapado");
        Check(html.Contains("layout single") && html.Contains("Sin foto de este mando"), "HTML: sin foto, la tabla a todo lo ancho");

        Check(html.Contains("width: fit-content") && !html.Contains("object-fit"), "HTML: al imprimir, el marco de los números mide lo mismo que la foto");

        Check(DeviceLayout.IdFor("346e:1000:ABC") == "346E_1000", "id de la foto = VID_PID");
        var layout = new DeviceLayout { Markers = new(StringComparer.OrdinalIgnoreCase) { ["hat1"] = new(0.5, 0.5), ["y"] = new(0.1, 0.2), ["b3"] = new(0.3, 0.3) } };
        Check(layout.Find("hat1.left") == new MarkerPosition(0.5, 0.5) && layout.Find("y<10") == new MarkerPosition(0.1, 0.2)
              && layout.Find("B3") == new MarkerPosition(0.3, 0.3) && layout.Find("b4") is null,
              "posición: exacta o la del hat/eje entero");

        DcsAssignments(Check);

        try
        {
            ProfileSheet.Collect(ProfileFile.Parse("""{"devices":{"p":"FFF1:0001"},"bindings":[{"input":"p:b1","gesture":"rara","action":"K:X"}]}"""), "mal.json", catalog);
            Check(false, "perfil con errores: no hace la hoja");
        }
        catch (InvalidDataException)
        {
            Check(true, "perfil con errores: no hace la hoja");
        }
        return fails;
    }

    /// <summary>Lo asignado en los controles del propio DCS (Config\Input) también sale en la hoja, con su asiento.</summary>
    private static void DcsAssignments(Action<bool, string> check)
    {
        static string Diff(string section, string kind, string key, string name, string extra = "") =>
            $"local diff = {{\n\t[\"{section}\"] = {{\n\t\t[\"d3079pnil\"] = {{\n\t\t\t[\"{kind}\"] = {{\n\t\t\t\t[1] = {{\n{extra}\t\t\t\t\t[\"key\"] = \"{key}\",\n" +
            $"\t\t\t\t}},\n\t\t\t}},\n\t\t\t[\"name\"] = \"{name}\",\n\t\t}},\n\t}},\n}}\nreturn diff";

        var axis = DcsInputFiles.Parse(Diff("axisDiffs", "changed", "JOY_RZ", "Rudder", "[\"filter\"] = { [\"curvature\"] = { [1] = 0.25, }, [\"invert\"] = false, },\n"));
        var mod = DcsInputFiles.Parse(Diff("keyDiffs", "added", "JOY_BTN_POV1_U", "Say \\\"hi\\\"", "[\"reformers\"] = { [1] = \"JOY_BTN5\", [2] = \"LShift\", },\n"));
        check(axis is [{ Part: "rz", Name: "Rudder" }] && mod is [{ Part: "hat1.up", Name: "Say \"hi\"", Modifiers: "b5 + LShift" }]
              && DcsInputFiles.Parse(Diff("keyDiffs", "removed", "JOY_BTN1", "Quitado")).Count == 0,
              "controles de DCS: ejes con curva, hats y modificadores; lo quitado no sale");

        var root = Path.Combine(Path.GetTempPath(), $"rigcontrol-input-{Guid.NewGuid():N}");
        try
        {
            void Write(string folder, string device, string lua, int daysOld = 0)
            {
                var dir = Directory.CreateDirectory(Path.Combine(root, folder, "joystick")).FullName;
                var f = Path.Combine(dir, device + ".diff.lua");
                File.WriteAllText(f, lua);
                File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-daysOld));
            }
            Write("AH-64D_BLK_II_CPG", "Palanca {8D80CA40-1FA8-11f0-8009-444553540000}", Diff("keyDiffs", "added", "JOY_BTN3", "LHG TADS FOV Switch - Z (Zoom)"));
            Write("AH-64D_BLK_II_PLT", "Palanca {8D80CA40-1FA8-11f0-8009-444553540000}", Diff("keyDiffs", "added", "JOY_BTN7", "Nuevo"));
            Write("AH-64D_BLK_II_PLT", "Palanca {8D807C20-1FA8-11f0-8008-444553540000}", Diff("keyDiffs", "added", "JOY_BTN8", "Viejo"), daysOld: 300);
            Write("AH-64D_BLK_II_CPG", "Panel + ICP {E1435A60-329C-11f0-8004-444553540000}", Diff("keyDiffs", "added", "JOY_BTN19", "RHG MTT <Promote>"));
            Write("AH-64D_BLK_II_CPG", "Roto {E1435A60-329C-11f0-8004-444553540001}", "local diff = { [\"keyDiffs\"] = {");
            Write("UH-1H", "Palanca {8D80CA40-1FA8-11f0-8009-444553540000}", Diff("keyDiffs", "added", "JOY_BTN9", "Otro avión"));
            var catalog = new DeviceCatalog
            {
                Devices =
                [
                    new CatalogEntry { Key = "FFF1:0001:XYZ", Alias = "Palanca", ProductName = "Palanca", Vid = "FFF1", Pid = "0001" },
                    new CatalogEntry { Key = "FFF1:0002", Alias = "ICP", ProductName = "Panel + ICP", Vid = "FFF1", Pid = "0002" },
                    new CatalogEntry { Key = "FFF1:0003", Alias = "Sin uso", ProductName = "Sin uso", Vid = "FFF1", Pid = "0003" },
                ],
            };
            var file = ProfileFile.Parse("""
                {"name":"Apache","sim":"dcs","aircraft":["dcs:ah-64d_blk_ii"],"devices":{"p":"FFF1:0001"},
                 "bindings":[{"input":"p:b3","gesture":"press","action":"D:PLT_X 2"}]}
                """);
            var (_, devices) = ProfileSheet.Collect(file, "a.json", catalog, root);
            check(devices is [{ Alias: "p" } p, { Alias: "", Name: "ICP (Panel + ICP)" } icp]
                  && p.Inputs.Select(i => i.Part).SequenceEqual(["b3", "b7"])
                  && p.Inputs[0].Rows is [{ Dcs: null }, { Dcs: "Artillero (CPG)", Description: "LHG TADS FOV Switch - Z (Zoom)" }]
                  && p.Inputs[1].Rows is [{ Dcs: "Piloto", Description: "Nuevo" }] && icp.Inputs is [{ Part: "b19" }],
                  "controles de DCS: por asiento, junto a los del perfil; el archivo más nuevo de cada mando; mandos que solo se usan en DCS");
            var html = ProfileSheet.BuildHtml(file, "a.json", catalog, root);
            check(html.Contains("RHG MTT &lt;Promote&gt;") && html.Contains("solo en DCS") && html.Split("RigControl también usa esta entrada").Length == 2,
                  "HTML: asignaciones de DCS escapadas y aviso en la entrada que usan los dos");
            check(ProfileSheet.Collect(file, "a.json", catalog).Devices is [{ Inputs.Count: 1 }], "sin carpeta de DCS: solo lo del perfil");

            // Hoja abierta que se pone al día sola.
            var profile = Path.Combine(root, "apache.json");
            var output = Path.Combine(root, "hojas");
            File.WriteAllText(profile, """
                {"name":"Apache","sim":"dcs","aircraft":["dcs:ah-64d_blk_ii"],"devices":{"p":"FFF1:0001"},
                 "bindings":[{"input":"p:b3","gesture":"press","action":"D:PLT_X 2"}]}
                """);
            string Version() => File.ReadAllText(Path.Combine(output, "apache.version.js"));
            var page = ProfileSheet.WriteHtml(profile, catalog, root, output);
            var first = Version();
            ProfileSheet.WriteHtml(profile, catalog, root, output);
            check(first.Contains("rigcontrolSheet(") && Version() == first && File.ReadAllText(page).Contains("apache.version.js")
                  && !File.ReadAllText(page).Contains("@@"), "hoja sin cambios: misma versión (la página no se recarga)");
            var updates = 0;
            using (new SheetWatcher(profile, () => { ProfileSheet.WriteHtml(profile, catalog, root, output); Interlocked.Increment(ref updates); }, root, delayMs: 100))
            {
                bool WaitFor(Func<bool> done) => SpinWait.SpinUntil(done, 5000);
                Write("AH-64D_BLK_II_CPG", "Panel + ICP {E1435A60-329C-11f0-8004-444553540000}", Diff("keyDiffs", "added", "JOY_BTN20", "Cambiado en DCS"));
                var dcs = WaitFor(() => Volatile.Read(ref updates) > 0) && File.ReadAllText(page).Contains("Cambiado en DCS") && Version() != first;
                var good = File.ReadAllText(profile);
                var second = Version();
                File.WriteAllText(profile, good[..60]); // a medias: se conserva la hoja
                Thread.Sleep(500);
                var kept = Version() == second;
                var before = Volatile.Read(ref updates);
                File.WriteAllText(profile, good.Replace("\"Apache\"", "\"Apache nuevo\""));
                var edited = WaitFor(() => Volatile.Read(ref updates) > before) && File.ReadAllText(page).Contains("Apache nuevo");
                check(dcs && kept && edited, $"hoja vigilada: se rehace al cambiar DCS ({dcs}) o el perfil ({edited}); con el perfil a medias se conserva ({kept})");
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
