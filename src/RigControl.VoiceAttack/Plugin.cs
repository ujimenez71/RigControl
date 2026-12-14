using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;

namespace RigControl.VoiceAttack
{
    /// <summary>
    /// Interfaz v4 de los complementos de VoiceAttack (todo estático). El protocolo está descrito en VoiceLink (Core).
    /// VoiceAttack suele ir como administrador: este código solo entiende órdenes inofensivas (cambiar de perfil,
    /// hablar y escuchar), nunca ejecuta nada que llegue por la tubería.
    /// </summary>
    public static class Plugin
    {
        private const string PipeName = "RigControl.Voz";
        private const int RetryMs = 2000;

        private static readonly object Gate = new object();
        private static dynamic _va;
        private static NamedPipeClientStream _pipe;
        private static SpeechSynthesizer _voice;
        private static CancellationTokenSource _stop;

        public static string VA_DisplayName() => "RigControl";

        public static string VA_DisplayInfo() =>
            "Pasa a RigControl las frases de sus perfiles de voz, que las convierte en órdenes para DCS, MSFS o IL-2.";

        public static Guid VA_Id() => new Guid("6f0c2b6e-6a0b-4d0e-9a7e-5d3b1f7c24a1");

        public static void VA_Init1(dynamic vaProxy)
        {
            _va = vaProxy;
            _stop = new CancellationTokenSource();
            vaProxy.ProfileChanged += new Action<Guid?, Guid?, string, string>((from, to, fromName, toName) => SendProfile("perfil"));
            var token = _stop.Token;
            new Thread(() => Loop(token)) { IsBackground = true, Name = "RigControl" }.Start();
        }

        public static void VA_Exit1(dynamic vaProxy)
        {
            _stop?.Cancel();
            lock (Gate) { _pipe?.Dispose(); _pipe = null; }
            _voice?.Dispose();
        }

        public static void VA_StopCommand() => _voice?.SpeakAsyncCancelAll();

        /// <summary>Una frase reconocida: el contexto es su clave en el perfil de RigControl.</summary>
        public static void VA_Invoke1(dynamic vaProxy)
        {
            string key = vaProxy.Context;
            if (string.IsNullOrEmpty(key)) return;
            string spoken = "";
            try { spoken = vaProxy.Utility.ParseTokens("{LASTSPOKENCMD}"); } catch (Exception) { }
            if (!Send("frase", key, spoken))
                WriteLog("orange", "Orden no enviada: RigControl no tiene la ejecución iniciada. Pulsa Iniciar en su pantalla Ejecución.");
        }

        // ------------------------------------------------------------ conexión

        private static void Loop(CancellationToken stop)
        {
            while (!stop.IsCancellationRequested)
            {
                var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                try
                {
                    pipe.Connect(50);
                    lock (Gate) _pipe = pipe;
                    SendProfile("hola");
                    WriteLog("green", "Conectado con RigControl.");
                    Read(pipe);
                    WriteLog("blank", "RigControl ha detenido la ejecución.");
                }
                catch (TimeoutException) { }        // RigControl cerrado o sin la ejecución iniciada
                catch (IOException) { }
                catch (ObjectDisposedException) { } // VoiceAttack se cierra
                catch (UnauthorizedAccessException) { }
                finally
                {
                    lock (Gate) if (ReferenceEquals(_pipe, pipe)) _pipe = null;
                    pipe.Dispose();
                }
                stop.WaitHandle.WaitOne(RetryMs);
            }
        }

        private static void Read(Stream pipe)
        {
            // Sin "using": al cerrar el lector se cerraría la tubería, que ya cierra Loop.
            var reader = new StreamReader(pipe, new UTF8Encoding(false));
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                try { Handle(line.Split('\t')); }
                catch (Exception ex) { WriteLog("red", "RigControl: " + ex.Message); }
            }
        }

        private static bool Send(params string[] fields)
        {
            var line = string.Join("\t", fields.Select(f => (f ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ')));
            var bytes = Encoding.UTF8.GetBytes(line + "\n");
            lock (Gate)
            {
                if (_pipe == null || !_pipe.IsConnected) return false;
                try { _pipe.Write(bytes, 0, bytes.Length); return true; }
                catch (IOException) { return false; }
                catch (ObjectDisposedException) { return false; }
            }
        }

        /// <summary>"hola" (al conectar, con la versión) o "perfil": el perfil activo y la huella con que se generó.</summary>
        private static void SendProfile(string verb)
        {
            string name = "", tag = "", version = "";
            try { name = _va.Profile.Name(); tag = _va.Profile.AuthorTag1(); } catch (Exception) { }
            if (verb == "hola")
            {
                try { version = _va.VAVersion.ToString(); } catch (Exception) { }
                Send(verb, version, name, tag);
            }
            else Send(verb, name, tag);
        }

        // ------------------------------------------------------------ órdenes de RigControl

        private static void Handle(string[] m)
        {
            switch (m[0])
            {
                case "perfil" when m.Length > 2:
                    SwitchProfile(new Guid(m[1]), m[2]);
                    break;
                case "decir" when m.Length > 1:
                    Speak(m[1]);
                    break;
                case "escuchar" when m.Length > 1:
                    bool on = m[1] == "alternar" ? !(bool)_va.State.GetListeningEnabled() : m[1] == "1";
                    _va.State.SetListeningEnabled(on);
                    break;
            }
        }

        /// <summary>Por identificador; si no, por nombre (perfil importado a mano). Al cambiar, VoiceAttack avisa con ProfileChanged.</summary>
        private static void SwitchProfile(Guid id, string name)
        {
            string current = _va.Profile.Name();
            if (current == name) SendProfile("perfil"); // ya es el activo: RigControl solo necesita la huella
            else if ((bool)_va.Profile.Exists(id)) _va.Profile.SwitchTo(id);
            else if ((bool)_va.Profile.Exists(name)) _va.Profile.SwitchTo(name);
            else Send("sinperfil", id.ToString());
        }

        private static void Speak(string text)
        {
            if (_voice == null)
            {
                var voice = new SpeechSynthesizer();
                voice.SetOutputToDefaultAudioDevice();
                // La voz por defecto de Windows puede ser inglesa: mejor una española si la hay.
                var spanish = voice.GetInstalledVoices().FirstOrDefault(v => v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName == "es");
                if (spanish != null) voice.SelectVoice(spanish.VoiceInfo.Name);
                _voice = voice;
            }
            _voice.SpeakAsyncCancelAll(); // la respuesta nueva manda sobre la anterior
            _voice.SpeakAsync(text);
        }

        private static void WriteLog(string color, string text)
        {
            try { _va.WriteToLog(text, color); } catch (Exception) { }
        }
    }
}
