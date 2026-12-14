using System.IO.Compression;
using System.IO.Pipes;
using System.Text;
using System.Xml.Linq;
using RigControl.Core;
using RigControl.Core.Bindings;
using RigControl.Core.Voice;

namespace RigControl.Tests;

/// <summary>Voz: frases, compilación, motor, perfil de VoiceAttack, enlace (tubería real) e instalación en una carpeta temporal.</summary>
internal static class VoiceTests
{
    private const string Json = """
    {
      "name": "Prueba", "sim": "msfs", "aircraft": ["c172"],
      "devices": { "yoke": "294B:1900" },
      "bindings": [ {"input":"yoke:b1","gesture":"hold","action":"voz:escuchar"} ],
      "voice": [
        {"say":"Tren  arriba; [sube;recoge] el tren","action":"K:GEAR_UP","reply":"Tren arriba"},
        {"say":"luces","action":"K:LUCES_OFF","when":{"state":"A:LIGHT NAV"},"reply":"Apagadas"},
        {"say":"luces","action":"K:LUCES_ON","reply":"Encendidas"},
        {"say":"altitud","reply":"Altitud {A:INDICATED ALTITUDE, feet|0.0} pies"},
        {"say":"solo con shift","action":"K:X","when":{"input":"yoke:b2"}}
      ]
    }
    """;

    private sealed class FakeLink : IVoiceLink
    {
        public readonly Queue<VoiceMessage> In = new();
        public readonly List<string> Out = [];
        public bool Connected { get; set; }
        public bool TryReceive(out VoiceMessage m) => In.TryDequeue(out m);
        public void Send(string verb, params string[] args) => Out.Add(string.Join("|", args.Prepend(verb)));
        public void Dispose() { }
    }

    private sealed class FakeSim : ISimOutput
    {
        public bool IsConnected { get; set; } = true;
        public readonly List<string> Sent = [];
        public double[] Values { get; set; } = [];
        public bool Send(ActionSpec a) { Sent.Add(a.Name); return true; }
        public void Prepare(CompiledProfile p) { }
        public void Tick(long t) { }
    }

    /// <summary>Lo mismo que hace RunSession con la voz, sin dispositivos.</summary>
    private sealed class Sink(ActionDispatcher inner, VoiceOutput voice) : IActionSink
    {
        public double[] Values => inner.Values;
        public void OnAction(Binding b, ActionPhase p, long t) => inner.OnAction(b, p, t);
        public void OnVoice(VoiceCommand c, long t)
        {
            inner.MacroFinished ??= (b, failed) => voice.MacroFinished(b, Context(), failed);
            voice.Execute(c, inner, Context(), t);
        }
        private IcpContext Context() => new(inner.Values, null, "Prueba", "c172", DateTime.Now);
    }

    public static int Run()
    {
        var fails = 0;
        void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "OK  " : "FALLO")} {what}"); if (!ok) fails++; }

        // ---- frases
        string[] Expand(string s) => VoicePhrases.TryExpand(s, out var p, out _) ? p : [];
        bool Bad(string s) => !VoicePhrases.TryExpand(s, out _, out var e) && e is { Length: > 0 };
        Check(Expand("Tren  Arriba; sube el tren;").SequenceEqual(["tren arriba", "sube el tren"]), "alternativas, mayúsculas, espacios y \";\" final");
        Check(Expand("[sube;recoge] el tren [ya;]").SequenceEqual(["sube el tren ya", "sube el tren", "recoge el tren ya", "recoge el tren"]), "opciones y parte opcional");
        Check(Expand("canal [1..3]").SequenceEqual(["canal 1", "canal 2", "canal 3"]), "rango de números");
        Check(Bad("") && Bad(" ; ") && Bad("a [b") && Bad("a b]") && Bad("a [b [c]]") && Bad("[a;]") && Bad("[]") && Bad("x {CMD}") && Bad("*todo*"), "frases mal escritas: error");
        Check(Bad("n [1..5000]") && Bad("n [1..100] [1..100]") && Bad("n [5..2]") && Bad("n [-2000000000..2000000000]"), "demasiadas frases o rango al revés: error (sin agotar memoria)");

        // ---- compilar
        CompiledProfile? Compile(string json, out List<string> errors)
        {
            var (p, e) = ProfileCompiler.Compile(ProfileFile.Parse(json));
            errors = e;
            return p;
        }
        var profile = Compile(Json, out var errors0)!;
        Check(profile is { Voice.Length: 5 }, $"compila 5 órdenes de voz {string.Join(" | ", errors0)}");
        if (profile is null) return fails;
        Check(profile.Voice[0].Phrases.Length == 3 && profile.Voice[0].Key == "tren arriba; [sube;recoge] el tren", "clave normalizada y 3 frases");
        bool Fails(string voice, string text)
        {
            Compile($$"""{ "sim":"msfs", "voice": [{{voice}}] }""", out var e);
            return e.Any(x => x.Contains(text, StringComparison.Ordinal));
        }
        Check(Fails("""{"say":"a"}""", "falta \"action\""), "sin acción ni respuesta: error");
        Check(Fails("""{"say":"a","action":"K:X"},{"say":"A","action":"K:Y"}""", "con la misma condición"), "la misma frase dos veces: error");
        Check(Fails("""{"say":"a;b","action":"K:X"},{"say":"c;b","action":"K:Y"}""", "\"b\" también dispara"), "dos órdenes que comparten una frase: error");
        Check(Fails("""{"say":"a","reply":"{D:UHF}"}""", "DCS-BIOS"), "respuesta con D: en un perfil de MSFS: error");
        Check(Fails("""{"say":"a","action":"voz:callar"}""", "voz:escuchar"), "voz: solo admite escuchar");
        Check(Fails("""{"say":"a","action":"K:X","when":{"layer":"no"}}""", "no existe"), "condición con una capa que no existe: error");

        // ---- guardar
        var dir = Directory.CreateTempSubdirectory("rigcontrol-voz-").FullName;
        try
        {
            var path = Path.Combine(dir, "prueba.json");
            ProfileFile.Parse(Json).Save(path);
            var again = ProfileCompiler.Compile(ProfileFile.Load(path)).Profile;
            Check(again is not null && VapFile.Tag(again) == VapFile.Tag(profile) && again.Voice[3].Reply is not null, "guardar y volver a leer conserva la voz");
            Check(File.ReadAllLines(path).Count(l => l.TrimStart().StartsWith("{\"say\"", StringComparison.Ordinal)) == 5, "una orden por línea");
            new ProfileFile { Name = "x" }.Save(path);
            Check(!File.ReadAllText(path).Contains("voice", StringComparison.Ordinal), "sin órdenes no se escribe \"voice\"");

            fails += EngineAndReplies(profile, Check);
            MacroChecks(Check);
            SpeakerChecks(Check);
            VapChecks(profile, Check);
            LinkChecks(Check);
            InstallChecks(dir, Check);
        }
        finally { Directory.Delete(dir, recursive: true); }
        return fails;
    }

    private static int EngineAndReplies(CompiledProfile profile, Action<bool, string> check)
    {
        var link = new FakeLink();
        using var voice = new VoiceOutput(link);
        var sim = new FakeSim { Values = [0, 1234.5] };
        using var dispatcher = new ActionDispatcher(null, sim, dryRun: false, voice: voice);
        dispatcher.ProfileLoaded(profile);
        voice.SetProfile(profile);
        var engine = new BindingEngine(profile, new Sink(dispatcher, voice));
        check(link.Out.Count == 0, "sin VoiceAttack no se manda nada");

        link.Connected = true;
        link.In.Enqueue(new("hola", ["1.16", "Otro", ""]));
        check(voice.Next() is null && voice.Connected, "saludo del complemento");
        check(link.Out.SequenceEqual([$"perfil|{VapFile.Id(profile)}|RigControl - Prueba", "escuchar|0"]),
              $"pide su perfil y, con botón para hablar, deja de escuchar ({string.Join(" ; ", link.Out)})");

        link.In.Enqueue(new("sinperfil", ["x"]));
        voice.Next();
        check(voice.Problem.Contains("no tiene el perfil", StringComparison.Ordinal), "avisa si VoiceAttack no tiene el perfil");
        link.In.Enqueue(new("perfil", ["RigControl - Prueba", "rigcontrol-vieja"]));
        voice.Next();
        check(voice.Problem.Contains("han cambiado", StringComparison.Ordinal), "avisa si las frases instaladas son viejas");
        link.In.Enqueue(new("perfil", ["RigControl - Prueba", VapFile.Tag(profile)]));
        voice.Next();
        check(voice.Problem.Length == 0, "con la huella buena, sin avisos");

        link.Out.Clear();
        string Say(string key)
        {
            sim.Sent.Clear();
            link.Out.Clear();
            link.In.Enqueue(new("frase", [key, "lo dicho"]));
            var phrase = voice.Next();
            var r = engine.Say(phrase!, 0);
            return $"{r}: {string.Join(",", sim.Sent)} / {string.Join(",", link.Out)}";
        }
        string Is(string key, string expected) { var got = Say(key); check(got == expected, $"«{key}» -> {got}"); return got; }
        Is("tren arriba; [sube;recoge] el tren", "Done: GEAR_UP / decir|Tren arriba");
        Is("luces", "Done: LUCES_ON / decir|Encendidas");
        sim.Values = [1, 1234.5];
        dispatcher.Tick(0);
        Is("luces", "Done: LUCES_OFF / decir|Apagadas");
        Is("altitud", "Done:  / decir|Altitud 1234,5 pies");
        Is("solo con shift", "NoCondition:  / ");
        engine.SetInput(Array.IndexOf(profile.InputNames, "yoke:b2"), true, 0);
        Is("solo con shift", "Done: X / ");
        Is("no existe", "Unknown:  / ");
        sim.Values = [1, double.NaN];
        dispatcher.Tick(0);
        Is("altitud", "Done:  / decir|" + VoiceOutput.NoData);
        sim.IsConnected = false;
        Is("tren arriba; [sube;recoge] el tren", "Done:  / decir|" + VoiceOutput.NotSent);

        link.Out.Clear();
        var ptt = Array.IndexOf(profile.InputNames, "yoke:b1");
        engine.SetInput(ptt, true, 10);
        engine.SetInput(ptt, false, 20);
        check(link.Out.SequenceEqual(["escuchar|1", "escuchar|0"]), "botón para hablar: escucha solo mientras se mantiene");
        link.Connected = false;
        voice.Next();
        check(!voice.Connected && !voice.Listen(true), "al cerrarse VoiceAttack se nota");
        return 0;
    }

    /// <summary>Listas de acciones ("actions") en botones y voz, con el reloj a mano.</summary>
    private static void MacroChecks(Action<bool, string> check)
    {
        const string json = """
        {
          "name": "Listas", "sim": "msfs", "devices": { "yoke": "294B:1900" },
          "bindings": [
            {"input":"yoke:b1","gesture":"press","actions":["K:UNO","espera:500","K:DOS","K:TRES"]},
            {"input":"yoke:b2","gesture":"press","action":"K:SUELTA"}
          ],
          "voice": [
            {"say":"preparar despegue","actions":["K:LUCES","K:FLAPS","espera:1000"],"reply":"Listo"},
            {"say":"solo voz","action":"L:MiVar=1"}
          ]
        }
        """;
        List<string> Errors(string binding) =>
            ProfileCompiler.Compile(ProfileFile.Parse($$"""{ "devices": { "y": "294B:1900" }, "bindings": [ {"input":"y:b1",{{binding}}} ] }""")).Errors;
        void Bad(string binding, string text, string what)
        {
            var e = Errors(binding);
            check(e.Any(x => x.Contains(text, StringComparison.Ordinal)), $"{what}: error ({e.FirstOrDefault()})");
        }
        Bad("\"gesture\":\"press\"", "falta \"action\"", "sin action ni actions");
        Bad("\"gesture\":\"press\",\"actions\":[]", "vacía", "lista vacía");
        Bad("\"gesture\":\"press\",\"action\":\"K:A\",\"actions\":[\"K:B\"]", "no las dos", "action y actions a la vez");
        Bad("\"gesture\":\"hold\",\"actions\":[\"K:A\",\"K:B\"]", "no vale \"hold\"", "lista en un hold");
        Bad("\"gesture\":\"press\",\"actions\":[\"K:A\",\"espera:x\"]", "acción 2 de la lista", "espera mal escrita");
        Bad("\"gesture\":\"press\",\"actions\":[\"K:A\",\"espera:99999\"]", "30000", "espera demasiado larga");
        Bad("\"gesture\":\"press\",\"actions\":[\"espera:5\",\"K:A\"]", "empezar por una espera", "empezar esperando");
        Bad("\"gesture\":\"press\",\"actions\":[\"K:A\",\"voz:escuchar\"]", "dentro de una lista", "voz:escuchar en una lista");

        Bad("\"gesture\":\"press\",\"action\":\"key:W@20\"", "tras la @", "pulsación demasiado corta");
        Bad("\"gesture\":\"press\",\"action\":\"key:W@\"", "tras la @", "pulsación sin milisegundos");
        Bad("\"gesture\":\"hold\",\"action\":\"key:W@700\"", "con \"hold\"", "pulsación larga en un hold");
        var longKey = ProfileCompiler.Compile(ProfileFile.Parse("""{ "devices": { "y": "294B:1900" }, "bindings": [ {"input":"y:b1","gesture":"press","actions":["key:W@700","espera:100","key:S"]} ] }""")).Profile;
        check(longKey?.Bindings[0].Steps is [{ Output.PressMs: 700, WaitMs: 850 }, { Output.PressMs: 0, WaitMs: MacroStep.GapMs }],
              "tras una pulsación larga, la acción siguiente espera a que se suelte la tecla");
        check(ActionDescriber.Describe("key:W@700") == "Tecla W mantenida 700 ms", "se describe como pulsación larga");

        var file = ProfileFile.Parse(json);
        var (profile, errors) = ProfileCompiler.Compile(file);
        check(profile is not null, $"compila listas en botones y voz {string.Join(" | ", errors)}");
        if (profile is null) return;
        check(string.Join(",", profile.AllActions().Select(a => a.Name)) == "UNO,DOS,TRES,SUELTA,LUCES,FLAPS,MiVar",
              "se registran en MSFS también las acciones de las listas y las que solo están en la voz");
        var path = Path.Combine(Path.GetTempPath(), $"rigcontrol-listas-{Environment.ProcessId}.json");
        file.Save(path);
        var text = File.ReadAllText(path);
        File.Delete(path);
        check(text.Contains("\"actions\":[\"K:UNO\",\"espera:500\",\"K:DOS\",\"K:TRES\"]", StringComparison.Ordinal) && !text.Contains("\"action\":\"\"", StringComparison.Ordinal),
              "se guarda la lista, sin un \"action\" vacío al lado");

        var link = new FakeLink { Connected = true };
        using var voice = new VoiceOutput(link);
        var sim = new FakeSim();
        using var d = new ActionDispatcher(null, sim, dryRun: false, voice: voice);
        d.ProfileLoaded(profile);
        voice.SetProfile(profile);
        var sink = new Sink(d, voice);
        var engine = new BindingEngine(profile, sink);
        link.Out.Clear();
        long t = 1000;
        var log = new List<string>();
        void Run(long ms)
        {
            for (var end = t + ms; t < end;)
            {
                t += 16;
                var n = sim.Sent.Count;
                engine.Tick(t);
                d.Tick(t);
                foreach (var s in sim.Sent.Skip(n)) log.Add($"{s}@{(t - 1000) / 100 * 100}");
            }
        }

        engine.SetInput(0, true, t);
        check(sim.Sent.SequenceEqual(["UNO"]), "la primera acción sale al pulsar");
        engine.SetInput(0, false, t + 5);
        engine.SetInput(0, true, t + 10); // segunda pulsación a medias
        engine.SetInput(1, true, t + 10); // otro botón, mientras tanto
        Run(1500);
        check(string.Join(",", log) == "DOS@600,TRES@700" && sim.Sent.SequenceEqual(["UNO", "SUELTA", "DOS", "TRES"]),
              $"las demás, en orden y con su espera; repetir a medias no la reinicia y otro botón no espera ({string.Join(",", sim.Sent)} {string.Join(",", log)})");
        check(d.ActiveMacros == 0, "la lista acaba");
        engine.SetInput(0, false, t);
        engine.SetInput(0, true, t);
        check(sim.Sent.Count == 5, "y se puede volver a lanzar");
        Run(1500);

        sim.Sent.Clear();
        engine.Say("preparar despegue", t);
        check(sim.Sent.SequenceEqual(["LUCES"]) && link.Out.Count == 0, "voz: empieza y aún no contesta");
        engine.Say("preparar despegue", t);
        check(link.Out.SequenceEqual(["decir|" + VoiceOutput.AlreadyRunning]), "repetir la frase a medias: «Ya está en marcha»");
        link.Out.Clear();
        Run(900);
        check(sim.Sent.SequenceEqual(["LUCES", "FLAPS"]) && link.Out.Count == 0, "la respuesta espera a la espera final");
        Run(500);
        check(link.Out.SequenceEqual(["decir|Listo"]), "y llega al terminar");

        link.Out.Clear();
        engine.Say("preparar despegue", t);
        sim.IsConnected = false;
        Run(1500);
        check(link.Out.SequenceEqual(["decir|No se ha podido enviar todo: ha fallado 1 acción de 2"]), $"si falla una, lo dice ({string.Join(",", link.Out)})");
        link.Out.Clear();
        engine.Say("preparar despegue", t);
        Run(1500);
        check(link.Out.SequenceEqual(["decir|" + VoiceOutput.NotSent]), "si fallan todas, también");

        sim.IsConnected = true;
        sim.Sent.Clear();
        link.Out.Clear();
        engine.Say("preparar despegue", t);
        d.ProfileLoaded(profile);
        Run(1500);
        check(sim.Sent.SequenceEqual(["LUCES"]) && link.Out.Count == 0 && d.ActiveMacros == 0, "al cambiar de perfil se corta la lista");
    }

    /// <summary>Voz natural: ajustes, aviso si no está y, si está descargada, una síntesis real sin sonido.</summary>
    private static void SpeakerChecks(Action<bool, string> check)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"rigcontrol-voz-{Environment.ProcessId}");
        Directory.CreateDirectory(dir);
        var settings = Path.Combine(dir, "voz.json");
        foreach (var (text, spoken) in new[]
                 {
                     ("Arrancando la APU", "Arrancando la A P U"), ("UHF: 305 coma 000", "U H F: 305 coma 000"), ("FM1 y FM uno", "F M 1 y F M uno"),
                     ("CMWS encendido", "C M W S encendido"), ("TADS y FLIR listos", "TADS y FLIR listos"), ("La A P U ya está", "La A P U ya está"),
                     ("A las 12, OK", "A las 12, OK"), ("TREN ARRIBA YA", "TREN ARRIBA YA"), ("APU", "A P U"), ("Él está en MSFS.", "Él está en M S F S."),
                 })
            check(NaturalVoice.SpellAcronyms(text) == spoken, $"siglas: «{text}» -> «{NaturalVoice.SpellAcronyms(text)}»");
        try
        {
            check(VoiceSettings.Load(settings) == new VoiceSettings(), "voz.json: si falta, lo normal");
            new VoiceSettings { Speed = 1.2, Volume = 40 }.Save(settings);
            check(VoiceSettings.Load(settings) is { Natural: true, Speed: 1.2, Volume: 40 }, "se guarda y se lee");
            File.WriteAllText(settings, """{ "speed": 99, "volume": -5 }""");
            check(VoiceSettings.Load(settings) is { Speed: VoiceSettings.MaxSpeed, Volume: 0 }, "valores fuera de rango: al límite");
            File.WriteAllText(settings, """{ "confidence": 5 }""");
            check(VoiceSettings.Load(settings).Confidence == VapFile.MinConfidence && new VoiceSettings().Confidence == 50, "nivel mínimo: 50 de serie y nunca casi cero");
            File.WriteAllText(settings, "{ roto");
            check(VoiceSettings.Load(settings) == new VoiceSettings(), "JSON roto: lo normal");

            using (var done = new ManualResetEventSlim())
            using (var none = new NaturalVoice(dir, settings, _ => true))
            {
                none.Speak("hola", done.Set);
                check(done.Wait(3000), "sin descargar: contesta la voz de Windows");
            }

            if (!PiperInstall.IsInstalled()) { Console.WriteLine("--   voz natural sin descargar: no se prueba la síntesis (RigProbe voz natural)"); return; }
            File.Delete(settings);
            var wavs = new System.Collections.Concurrent.BlockingCollection<byte[]>();
            var fallbacks = 0;
            // Solo se cerrará el Piper de esta prueba, no el de una ejecución de RigControl abierta a la vez.
            var others = System.Diagnostics.Process.GetProcessesByName("piper").Select(p => p.Id).ToHashSet();
            using var real = new NaturalVoice(null, settings, w => { if (w is not null) wavs.Add(w); return true; });
            double Seconds(byte[] w) => (w.Length - 44) / 2.0 / 22050;
            int Peak(byte[] w) => Enumerable.Range(22, w.Length / 2 - 22).Max(i => Math.Abs((int)BitConverter.ToInt16(w, i * 2)));
            byte[]? Say(string text) { real.Speak(text, () => Interlocked.Increment(ref fallbacks)); return wavs.TryTake(out var w, 10000) ? w : null; }
            var normal = Say("Puertas cerradas, señor. \"Uno\"");
            check(normal is { Length: > 20000 } && Peak(normal) > 5000, $"Piper habla ({(normal is null ? "nada" : $"{Seconds(normal):0.0} s")})");
            new VoiceSettings { Speed = 1.6, Volume = 20 }.Save(settings);
            var fast = Say("Puertas cerradas, señor. \"Uno\"");
            check(normal is not null && fast is not null && Seconds(fast) < Seconds(normal) * 0.85 && Peak(fast) < Peak(normal) / 5,
                  "velocidad y volumen nuevos, sin reiniciar nada");
            foreach (var p in System.Diagnostics.Process.GetProcessesByName("piper")) { using (p) if (!others.Contains(p.Id)) p.Kill(); }
            Thread.Sleep(300);
            check(Say("Sigo aquí") is not null && fallbacks == 0, "si Piper se cierra, se vuelve a abrir");
            new VoiceSettings { Natural = false }.Save(settings);
            real.Speak("hola", () => Interlocked.Increment(ref fallbacks));
            check(SpinWait.SpinUntil(() => Volatile.Read(ref fallbacks) == 1, 3000), "elegida la de Windows: la usa");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static void VapChecks(CompiledProfile profile, Action<bool, string> check)
    {
        var root = VapFile.Build(profile).Root!;
        var commands = root.Element("Commands")!.Elements("Command").ToList();
        check(commands.Count == 4, "perfil de VoiceAttack: una orden por frase distinta (las dos de «luces» son una)");
        var a = commands[0].Element("ActionSequence")!.Element("CommandAction")!;
        check((string)a.Element("ActionType")! == "ExternalInvoke" && (string)a.Element("Context")! == VapFile.PluginId.ToString()
              && (string)a.Element("Context4")! == profile.Voice[0].Key, "llama al complemento con la clave de la frase");
        check((string)root.Element("AuthorTag1")! == VapFile.Tag(profile) && (string)root.Element("InternalID")! == VapFile.Id(profile).ToString(), "huella e identificador");
        var strict = VapFile.Build(profile, 70).Root!;
        check((string)root.Element("Confidence")! == "50" && (string)strict.Element("Confidence")! == "70" && (string)strict.Element("OverrideConfidence")! == "true"
              && (string)strict.Element("AuthorTag1")! == VapFile.Tag(profile, 70) && VapFile.Tag(profile, 70) != VapFile.Tag(profile),
              "nivel mínimo en el perfil; al cambiarlo, la huella avisa de que hay que reinstalar");
        check(XNode.DeepEquals(root, VapFile.Build(profile).Root), "generarlo dos veces da lo mismo");

        // Los nombres de los elementos tienen que existir en un perfil exportado por VoiceAttack (si está instalado).
        var sample = @"C:\Program Files\VoiceAttack\Apps\VAICOMPRO\Profiles\VAICOM PRO for DCS World.vap";
        if (!File.Exists(sample)) return;
        var known = XDocument.Load(sample).Descendants().Select(e => e.Name.LocalName).ToHashSet();
        var extra = root.DescendantsAndSelf().Select(e => e.Name.LocalName).Distinct().Where(n => !known.Contains(n)).ToList();
        check(extra.SequenceEqual(["AuthorTag1"]), $"elementos como los de VoiceAttack (fuera de la muestra: {string.Join(", ", extra)})");
    }

    private static void LinkChecks(Action<bool, string> check)
    {
        var name = "RigControl.Voz.prueba." + Environment.ProcessId;
        using var link = new VoiceLink(name);
        static bool Wait(Func<bool> f) => SpinWait.SpinUntil(f, 3000);
        for (var round = 1; round <= 2; round++)
        {
            using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            client.Connect(3000);
            check(Wait(() => link.Connected), $"tubería: conecta (vez {round})");
            // Partido en dos escrituras y con acentos: tiene que llegar entero.
            var bytes = Encoding.UTF8.GetBytes("frase\taltitud\tAltitud, ¿cuál?\nperfil\tX\t\n");
            client.Write(bytes, 0, 25);
            client.Flush();
            client.Write(bytes, 25, bytes.Length - 25);
            VoiceMessage m = default, m2 = default;
            check(Wait(() => link.TryReceive(out m)) && m.Verb == "frase" && m.Arg(1) == "Altitud, ¿cuál?", "llega la frase entera");
            check(Wait(() => link.TryReceive(out m2)) && m2.Verb == "perfil" && m2.Arg(0) == "X" && m2.Arg(5) == "", "y el mensaje siguiente");
            link.Send("decir", "uno\tdos\ntres");
            var reader = new StreamReader(client, Encoding.UTF8);
            check(reader.ReadLine() == "decir\tuno dos tres", "respuesta en una línea (sin tabuladores ni saltos colados)");
            client.Dispose();
            check(Wait(() => !link.Connected), "se nota la desconexión");
        }
    }

    private static void InstallChecks(string dir, Action<bool, string> check)
    {
        if (!OperatingSystem.IsWindows()) return;
        var va = Path.Combine(dir, "VoiceAttack");
        var profiles = Path.Combine(dir, "profiles");
        Directory.CreateDirectory(va);
        Directory.CreateDirectory(profiles);
        File.WriteAllText(Path.Combine(va, "VoiceAttack.exe"), "");
        File.WriteAllText(Path.Combine(profiles, "con.json"), Json);
        File.WriteAllText(Path.Combine(profiles, "sin.json"), """{ "name": "Sin voz" }""");
        File.WriteAllText(Path.Combine(profiles, "roto.json"), "{");
        var list = VoiceAttackInstall.ProfilesWithVoice(profiles);
        check(list.Count == 1 && list[0].Name == "Prueba", "solo cuentan los perfiles con voz (uno roto no estorba)");

        var package = Path.Combine(dir, "p.vax");
        File.WriteAllBytes(package, VapFile.Package(list));
        var install = new VoiceAttackInstall { Dir = va, Version = new Version(1, 16) };
        var none = new VoiceAttackOptions(true, false);
        check(VoiceAttackInstall.Check(install, none, false, 1, true).Any(c => c.Level == VoiceCheckLevel.Error), "antes de instalar: falta el complemento");
        check(VoiceAttackInstall.RunElevated([VoiceAttackInstall.ElevatedArg, va, package, Path.Combine(dir, "r.txt")]) == 0, "copia el complemento y el paquete");
        check(install.PluginUpToDate && File.Exists(install.PendingPackage), "están en Apps\\RigControl y Apps\\Import");
        using (var zip = ZipFile.OpenRead(install.PendingPackage))
            check(zip.Entries.Single().Name == "RigControl - Prueba.vap", "el paquete lleva el perfil en la raíz");
        File.Delete(install.PendingPackage);
        check(VoiceAttackInstall.Check(install, none, true, 1, true).All(c => c.Level == VoiceCheckLevel.Ok), "todo instalado e importado: sin avisos");
        check(VoiceAttackInstall.Check(install, new(false, true), true, 0, false).Count(c => c.Level != VoiceCheckLevel.Ok) == 4, "complementos apagados, administrador, sin español y sin frases: 4 avisos");
        check(VoiceAttackInstall.Check(null, none, false, 0, true) is [{ Level: VoiceCheckLevel.Error }], "sin VoiceAttack: un solo error");
        check(VoiceAttackInstall.Check(new() { Dir = va, Version = new(2, 1) }, none, false, 1, true) is [{ Level: VoiceCheckLevel.Error }], "VoiceAttack 2: no compatible");

        // Un paquete con un programa dentro (VoiceAttack lo copiaría a Apps) se rechaza.
        using (var zip = ZipFile.Open(package, ZipArchiveMode.Update)) zip.CreateEntry("Apps/x/malo.dll");
        check(VoiceAttackInstall.RunElevated([VoiceAttackInstall.ElevatedArg, va, package, Path.Combine(dir, "r.txt")]) == 1
              && !File.Exists(install.PendingPackage) && File.ReadAllText(Path.Combine(dir, "r.txt")).Contains("malo.dll", StringComparison.Ordinal),
              "un paquete con algo que no es un perfil no se instala");
        check(VoiceAttackInstall.RunElevated(["list"]) is null, "los argumentos normales no son una instalación");

        File.WriteAllText(Path.Combine(dir, "user.config"),
            """<configuration><s><setting name="EnablePlugins"><value>True</value></setting><setting name="RunAsAdmin"><value>False</value></setting></s></configuration>""");
        check(VoiceAttackInstall.ReadOptions(dir) == new VoiceAttackOptions(true, false), "lee las opciones de VoiceAttack");
        check(VoiceAttackInstall.ReadOptions(Path.Combine(dir, "no")) == new VoiceAttackOptions(null, null), "sin opciones: no se sabe");
    }
}
