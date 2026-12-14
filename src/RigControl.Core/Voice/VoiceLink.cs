using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading.Channels;

namespace RigControl.Core.Voice;

/// <summary>Un mensaje entre el complemento de VoiceAttack y RigControl: un verbo y sus datos.</summary>
public readonly record struct VoiceMessage(string Verb, string[] Args)
{
    public string Arg(int i) => i < Args.Length ? Args[i] : "";
}

/// <summary>Enlace con VoiceAttack (interfaz para poder probar VoiceOutput sin tuberías).</summary>
public interface IVoiceLink : IDisposable
{
    bool Connected { get; }
    /// <summary>Saca el siguiente mensaje recibido; no bloquea.</summary>
    bool TryReceive(out VoiceMessage message);
    /// <summary>Encola un mensaje; no bloquea. Sin conexión se descarta.</summary>
    void Send(string verb, params string[] args);
}

/// <summary>
/// Servidor de la tubería con nombre \\.\pipe\RigControl.Voz, a la que se conecta el complemento de VoiceAttack
/// (src/RigControl.VoiceAttack). Una línea UTF-8 por mensaje, con los campos separados por tabuladores:
///   VoiceAttack -> RigControl:  hola versión perfil huella | perfil nombre huella | frase clave dicho | sinperfil id
///   RigControl -> VoiceAttack:  perfil id nombre | decir texto | escuchar 1/0/alternar | log color texto
/// Solo puede abrirla el mismo usuario: VoiceAttack suele ir como administrador y RigControl no, y por eso el
/// servidor es RigControl (un proceso elevado sí puede conectar con uno normal; al revés, no).
/// Todo va en hilos propios: ni TryReceive ni Send esperan nunca, se llaman desde el bucle de 60 Hz.
/// </summary>
public sealed class VoiceLink : IVoiceLink
{
    public const string DefaultPipe = "RigControl.Voz";
    private const int MaxLine = 4096;
    private const int MaxPending = 64;

    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<VoiceMessage> _received = new();
    private readonly Task _loop;
    private volatile Channel<string>? _outgoing;

    public VoiceLink(string pipeName = DefaultPipe)
    {
        _pipeName = pipeName;
        _loop = Task.Run(LoopAsync);
    }

    public bool Connected => _outgoing is not null;

    public bool TryReceive(out VoiceMessage message) => _received.TryDequeue(out message);

    public void Send(string verb, params string[] args) =>
        _outgoing?.Writer.TryWrite(string.Join('\t', args.Prepend(verb).Select(Clean)));

    /// <summary>Un campo nunca puede partir la línea ni el mensaje.</summary>
    private static string Clean(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    private async Task LoopAsync()
    {
        var warned = false;
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = Create(_pipeName);
                warned = false;
                await pipe.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                await ServeAsync(pipe).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (pipe is null)
                {
                    // Otra ejecución (la app y RigProbe a la vez) ya atiende a VoiceAttack.
                    if (!warned) Log.Warning("Voz: ya hay otra ejecución de RigControl atendiendo a VoiceAttack.");
                    warned = true;
                    try { await Task.Delay(5000, _stop.Token).ConfigureAwait(false); } catch (OperationCanceledException) { }
                }
            }
            finally
            {
                _outgoing = null;
                pipe?.Dispose();
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        using var closed = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(MaxPending) { FullMode = BoundedChannelFullMode.DropOldest });
        var writer = WriteAsync(pipe, channel.Reader, closed.Token);
        _outgoing = channel;
        try { await ReadAsync(pipe, closed.Token).ConfigureAwait(false); }
        finally
        {
            _outgoing = null;
            channel.Writer.TryComplete();
            closed.Cancel();
            try { await writer.ConfigureAwait(false); } catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    private static async Task WriteAsync(Stream pipe, ChannelReader<string> lines, CancellationToken token)
    {
        await foreach (var line in lines.ReadAllAsync(token).ConfigureAwait(false))
        {
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), token).ConfigureAwait(false);
            await pipe.FlushAsync(token).ConfigureAwait(false);
        }
    }

    private async Task ReadAsync(Stream pipe, CancellationToken token)
    {
        var buffer = new byte[1024];
        var line = new List<byte>();
        while (true)
        {
            var n = await pipe.ReadAsync(buffer, token).ConfigureAwait(false);
            if (n == 0) return; // VoiceAttack cerrado
            for (var i = 0; i < n; i++)
            {
                if (buffer[i] != (byte)'\n')
                {
                    if (line.Count >= MaxLine) return; // no es nuestro complemento
                    line.Add(buffer[i]);
                    continue;
                }
                var parts = Encoding.UTF8.GetString([.. line]).TrimEnd('\r').Split('\t');
                line.Clear();
                if (parts[0].Length > 0 && _received.Count < MaxPending) _received.Enqueue(new VoiceMessage(parts[0], parts[1..]));
            }
        }
    }

    private static NamedPipeServerStream Create(string name)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        return CreateWindows(name);
    }

    [SupportedOSPlatform("windows")]
    private static NamedPipeServerStream CreateWindows(string name)
    {
        var security = new PipeSecurity();
        using var me = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(me.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                                               PipeOptions.Asynchronous, 4096, 4096, security); // con búfer, quien escribe no espera al que lee
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _loop.Wait(1000); } catch (AggregateException) { }
        _stop.Dispose();
    }
}
