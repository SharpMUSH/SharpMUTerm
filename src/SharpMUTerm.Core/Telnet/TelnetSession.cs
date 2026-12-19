using System.Reflection;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SharpMUTerm.Core.Telnet.Mssp;
using SharpMUTerm.Core.Protocols;
using SharpMUTerm.Core.Transport;
using TelnetNegotiationCore.Builders;
using TelnetNegotiationCore.Gmcp;
using TelnetNegotiationCore.Interpreters;
using TelnetNegotiationCore.Models;
using TelnetNegotiationCore.Protocols;

namespace SharpMUTerm.Core.Telnet;

/// <summary>Tuning knobs for a <see cref="TelnetSession"/>.</summary>
public sealed class TelnetSessionOptions
{
    /// <summary>
    /// The name a world uses to mean "follow CHARSET negotiation" rather than pinning an encoding.
    /// The default for a world, and the case this whole mechanism exists for.
    /// </summary>
    public const string AutoEncodingName = "auto";

    /// <summary>
    /// Preferred charsets, most-preferred first. Defaults to UTF-8 then Latin-1.
    /// <para>
    /// These must be the instances the platform's own encoding provider yields
    /// (<see cref="Encoding.UTF8"/>, not <c>new UTF8Encoding(false)</c>) — see <see cref="DefaultOrder"/>.
    /// </para>
    /// </summary>
    public Encoding[] CharsetOrder { get; init; } = DefaultOrder;

    /// <summary>
    /// An encoding that overrides whatever CHARSET negotiation settles on, or null — <c>auto</c>, the
    /// default — to follow negotiation.
    /// <para>
    /// An override is used for decoding <em>and</em> encoding regardless of what the server proposes.
    /// It is deliberately not a refusal to negotiate: the same encoding is still stated at the head of
    /// <see cref="CharsetOrder"/>, so a cooperative server agrees and the two sides hold one belief
    /// rather than two. Declining CHARSET outright would leave a server free to send whatever it liked
    /// while telling it nothing about what we can read, which is strictly worse — and RFC 2066 gives no
    /// way to say "this and only this" other than offering exactly that.
    /// </para>
    /// </summary>
    public Encoding? EncodingOverride { get; init; }

    /// <summary>Read buffer size in bytes.</summary>
    public int ReceiveBufferSize { get; init; } = 8192;

    /// <summary>
    /// What this client calls itself over TTYPE/MTTS, most specific first, or null to let
    /// TelnetNegotiationCore derive the list from the client identity (the name, then the terminal type).
    /// <para>
    /// The MTTS convention is that a server may ask for the terminal type repeatedly and gets a
    /// different answer each time: the client's <em>name</em> first, then a terminal type, then
    /// <c>MTTS &lt;bitvector&gt;</c>. The library's default answers <c>TNC</c> to the first — its own
    /// name, not ours — so every server this client has ever connected to has logged the wrong
    /// program. <see cref="SharpMUTermTerminalTypes"/> is the honest answer for the client; a tool that
    /// is not the client (a crawler) states what it is instead.
    /// </para>
    /// </summary>
    public IReadOnlyList<string>? TerminalTypes { get; init; } = SharpMUTermTerminalTypes;

    /// <summary>
    /// What the interactive client announces: its own name, the terminal class it renders as, and an
    /// MTTS bit vector claiming only what it actually does.
    /// <para>
    /// <b>2845</b> = ANSI (1) + UTF-8 (4) + 256 colours (8) + mouse tracking (16) + true colour (256)
    /// + MNES (512) + SSL (2048). Every one of those is implemented: SGR through MarkupString (<c>MarkupLineParser</c>), UTF-8
    /// through CHARSET negotiation, mouse through the pane drag/wheel/click routing, MNES through
    /// <see cref="MnesVariables"/> on NEW-ENVIRON, TLS through <c>TcpTransport</c>.
    /// </para>
    /// <para>
    /// Not <b>3853</b>, which the library claimed on our behalf and which is wrong in both directions:
    /// it asserted <b>MNES (512)</b> before this client registered NEW-ENVIRON, and
    /// <b>MSLP (1024)</b>, which is not implemented anywhere in the stack, while omitting the mouse
    /// tracking that is. A terminal-type string is a claim a server acts on; MTTS exists so a server
    /// can decide what to send us, and over-claiming makes it send what we cannot render.
    /// </para>
    /// <para>
    /// Deliberately absent: VT100 (2), because this is a line-oriented append-only view with no cursor
    /// addressing or erase; OSC colour palette (32), which we never emit; screen reader (64) and
    /// proxy (128), neither of which exist here.
    /// </para>
    /// </summary>
    public static IReadOnlyList<string> SharpMUTermTerminalTypes { get; } =
        ["SHARPMUTERM", "XTERM", "MTTS 2845"];

    /// <summary>
    /// What this client says over NEW-ENVIRON when a server asks (MNES): its name, version, terminal type and
    /// the same MTTS bit vector TTYPE ends on, so the two channels cannot disagree. Nothing about the machine:
    /// no <c>IPADDRESS</c>, no <c>USER</c>. No <c>CHARSET</c> either, because the answer is fixed when the
    /// connection opens and CHARSET may settle on something else afterwards, and the library has no way yet
    /// to send the <c>INFO</c> that would correct it.
    /// </summary>
    public static IReadOnlyDictionary<string, string> MnesIdentity(IReadOnlyList<string>? terminalTypes)
    {
        var types = terminalTypes is { Count: > 0 } ? terminalTypes : SharpMUTermTerminalTypes;
        var variables = new Dictionary<string, string>
        {
            [MnesVariables.ClientName] = GmcpHandshake.ClientName,
            [MnesVariables.ClientVersion] = GmcpHandshake.ClientVersion,
        };
        if (types.Count > 1 && !types[1].StartsWith("MTTS ", StringComparison.Ordinal))
        {
            variables[MnesVariables.TerminalType] = types[1];
        }

        if (types.FirstOrDefault(t => t.StartsWith("MTTS ", StringComparison.Ordinal)) is { } mtts)
        {
            variables[MnesVariables.Mtts] = mtts["MTTS ".Length..];
        }

        return variables;
    }

    /// <summary>
    /// How long the connection may sit silent before a keepalive goes out, or null for none — a
    /// world's <see cref="SharpMUTerm.Core.Configuration.WorldDefinition.KeepaliveSeconds"/>, resolved
    /// by <see cref="ResolveKeepalive"/>.
    /// <para>
    /// This is applied when the interpreter is built, so changing it takes effect on the next connect
    /// rather than on the open session: the library's <c>KeepAliveInterval</c> is init-only, by design
    /// — the idle loop reads it once when it starts.
    /// </para>
    /// </summary>
    public TimeSpan? KeepaliveInterval { get; init; }

    /// <summary>
    /// Whether to send <c>Core.Hello</c> and <c>Core.Supports.Set</c> once the server's GMCP is agreed
    /// (<see cref="GmcpHandshake"/>). On by default: it is what makes a server that waits to be told which
    /// modules a client wants send anything at all.
    /// </summary>
    public bool IntroduceOverGmcp { get; init; } = true;

    /// <summary>
    /// Modules asked for beyond <see cref="GmcpHandshake.DefaultModules"/>, each <c>Name Version</c> — a
    /// world's <see cref="SharpMUTerm.Core.Configuration.WorldDefinition.GmcpModules"/>.
    /// </summary>
    public IReadOnlyList<string> GmcpModules { get; init; } = [];

    /// <summary>
    /// Whether to answer a server's Pueblo hello (<c>This world is Pueblo 1.10 Enhanced.</c>) with
    /// <c>PUEBLOCLIENT</c>. Pueblo has no telnet option: the answer is a line of text, so it is sent only to a
    /// server that has announced Pueblo, and only when nothing else (MXP) already owns the markup. The world's
    /// content format decides it — see <c>WorldSession</c>.
    /// </summary>
    public bool AnnouncePueblo { get; init; } = true;

    /// <summary>
    /// Whether to agree MSP (option 90) when a server offers it. Registering the library's plugin is the
    /// statement that this client plays sound, so a session with nothing to play leaves it off and the
    /// server's <c>WILL MSP</c> is refused. Off by default; <c>WorldSession</c> sets it from
    /// <c>PlaysMedia</c>.
    /// </summary>
    public bool PlaysMsp { get; init; }

    /// <summary>The version this client announces as a Pueblo client; PennMUSH reads only the word.</summary>
    public const string PuebloVersion = "2.50";

    /// <summary>
    /// Turns a world's configured keepalive seconds into an interval the telnet library will accept,
    /// or null when there should be none.
    /// <para>
    /// Zero — the default, and what "off" is spelled as in the config — means no keepalive. Anything
    /// larger is clamped to the library's maximum rather than thrown at it, because this value arrives
    /// from a config file that may have been hand-edited: refusing to connect at all would be a worse
    /// answer than keeping the connection alive less often than asked.
    /// </para>
    /// <para>
    /// There is deliberately no clamp against the library's <em>minimum</em>. It is one second and this
    /// is a whole number of seconds, so every value that isn't already "off" satisfies it — a guard
    /// there could never fire, and an unreachable branch claiming to be a safety net is worse than
    /// none. If this ever becomes fractional, that changes.
    /// </para>
    /// </summary>
    public static TimeSpan? ResolveKeepalive(int seconds)
    {
        if (seconds <= 0)
        {
            return null;
        }

        var requested = TimeSpan.FromSeconds(seconds);
        return requested > TelnetInterpreter.MaximumKeepAliveInterval
            ? TelnetInterpreter.MaximumKeepAliveInterval
            : requested;
    }

    /// <summary>
    /// The default order, used when the app states none and as the tail of every stated one.
    /// <para>
    /// <b>These are the platform provider's own instances, and that is load-bearing.</b>
    /// TelnetNegotiationCore ranks the charsets a server offers by <c>IndexOf</c> over this list,
    /// against encodings it obtains from <see cref="Encoding.GetEncodings"/> — so an instance that does
    /// not compare <see cref="object.Equals(object)"/>-equal to the provider's ranks <em>below every
    /// one that does</em>. The head used to be <c>new UTF8Encoding(encoderShouldEmitUTF8Identifier:
    /// false)</c>, and <see cref="UTF8Encoding"/> compares that flag, so our first preference silently
    /// sorted last: a server offering both UTF-8 and Latin-1 was answered with Latin-1. The BOM that
    /// instance was avoiding is only ever emitted by <see cref="Encoding.GetPreamble"/>, which nothing
    /// in this stack calls — <see cref="Encoding.GetBytes(string)"/> never prepends one.
    /// </para>
    /// </summary>
    private static Encoding[] DefaultOrder => [Encoding.UTF8, Encoding.Latin1];

    /// <summary>
    /// The named encoding, or null when the name is missing, <c>auto</c>, or one this machine's
    /// encoding provider doesn't know.
    /// <para>
    /// An unknown name resolves to null — <c>auto</c> — rather than throwing: the F5 field accepts
    /// anything the provider might know, and a world whose encoding was renamed out from under it must
    /// still connect.
    /// </para>
    /// </summary>
    public static Encoding? ResolveEncoding(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Equals(AutoEncodingName, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return Encoding.GetEncoding(name.Trim());
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The app-wide preference order (<see cref="SharpMUTerm.Core.Configuration.AppConfiguration.CharsetOrder"/>)
    /// resolved to encodings, dropping names this machine doesn't know and never returning empty —
    /// something has to be assumed when a server never negotiates, and an empty order would leave
    /// nothing to assume.
    /// </summary>
    public static Encoding[] ResolveOrder(IEnumerable<string>? names)
    {
        if (names is null)
        {
            return DefaultOrder;
        }

        var resolved = new List<Encoding>();
        foreach (var name in names)
        {
            if (ResolveEncoding(name) is { } encoding && !resolved.Any(e => e.CodePage == encoding.CodePage))
            {
                resolved.Add(encoding);
            }
        }

        return resolved.Count == 0 ? DefaultOrder : resolved.ToArray();
    }

    /// <summary>
    /// The CHARSET preference order to state: a world's own override first — its configured
    /// <see cref="SharpMUTerm.Core.Configuration.WorldDefinition.Encoding"/>, when it is not
    /// <c>auto</c> — followed by <paramref name="appOrder"/>, each encoding listed once.
    /// <para>
    /// An override is offered rather than imposed silently, so a server that speaks RFC 2066 agrees to
    /// the thing we are going to use anyway. Preference order is a <em>negotiation</em>: a server that
    /// doesn't offer the head of the list simply lands further down it, and under <c>auto</c> that
    /// landing place is what the session then decodes with.
    /// </para>
    /// </summary>
    public static Encoding[] PreferEncoding(string? name, IEnumerable<string>? appOrder = null)
    {
        var order = ResolveOrder(appOrder);
        return ResolveEncoding(name) is { } preferred
            ? order.Where(e => e.CodePage != preferred.CodePage).Prepend(preferred).ToArray()
            : order;
    }

    /// <summary>
    /// How a world's encoding setting and the app's preference order become session options: the two
    /// halves are derived from the same string and must not be able to disagree, which is why they are
    /// resolved in one place rather than at the call site.
    /// </summary>
    /// <param name="encoding">A world's <c>encoding</c>: <c>auto</c>, or the name of an override.</param>
    /// <param name="appOrder">The app-wide preference order; null for the built-in default.</param>
    public static (Encoding[] Order, Encoding? Override) ResolveWorldEncoding(
        string? encoding, IEnumerable<string>? appOrder = null) =>
        (PreferEncoding(encoding, appOrder), ResolveEncoding(encoding));
}

/// <summary>
/// Wraps <see cref="TelnetInterpreter"/> (TelnetNegotiationCore) over an
/// <see cref="ITransport"/>. Negotiation output is written to the transport; inbound bytes
/// are fed to the interpreter, which strips telnet framing and hands back decoded data
/// bytes. Complete lines (newline) and prompts (GA/EOR) are surfaced via
/// <see cref="OutputReceived"/>.
/// </summary>
public sealed class TelnetSession : ITelnetSession
{
    // TelnetInterpreter.CurrentEncoding has an internal setter, which CharsetProtocol itself writes
    // through reflection once negotiation settles. We seed it the same way at connect time, for two
    // reasons. It *defaults to Encoding.UTF8* (TelnetStandardInterpreter.cs:46), and that default is
    // not inert: it is handed to CallbackOnSubmitAsync once per submitted line, and used to decode GMCP, MSDP and MSSP payloads and to encode everything we
    // send — so before negotiation, a
    // world pinned to a non-UTF-8 override, or a server that never implements RFC 2066 at all, would
    // decode against UTF-8 regardless of what this session decided. And because the seed is an
    // instance nothing else can produce, "has CHARSET settled?" becomes an exact reference comparison
    // rather than a guess about a value that might legitimately be UTF-8.
    private static readonly PropertyInfo? InterpreterEncodingProperty =
        typeof(TelnetInterpreter).GetProperty(nameof(TelnetInterpreter.CurrentEncoding)) is { CanWrite: true } p
            ? p
            : null;

    private readonly ITransport _transport;
    private readonly ILogger _logger;
    private readonly TelnetSessionOptions _options;

    /// <summary>
    /// The instance seeded into the interpreter at connect time, held so negotiation can be told apart
    /// from the seed by reference. Null when nothing has been seeded (before connect, or if the
    /// library ever stops exposing a writable property to seed).
    /// </summary>
    private Encoding? _seeded;

    /// <summary>What CHARSET's change callback last reported; written on the read loop, read anywhere.</summary>
    private volatile Encoding? _negotiated;

    private SessionEncoding _lastReported;

    private volatile TelnetInterpreter? _interpreter;
    private TelnetNegotiationCore.Connections.TelnetConnection? _connection;
    private CancellationTokenSource? _loopCts;
    private Task? _readLoop;
    private int _disconnected;
    private volatile bool _serverEchoesInput;

    public TelnetSession(ITransport transport, ILogger? logger = null, TelnetSessionOptions? options = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _logger = logger ?? NullLogger.Instance;
        _options = options ?? new TelnetSessionOptions();
    }

    public bool IsConnected => _transport.IsConnected && _interpreter is not null;

    public bool ServerEchoesInput => IsConnected && _serverEchoesInput;

    /// <summary>
    /// The encoding this session is decoding and encoding with now, and why — derived, never cached,
    /// so it is exact at the moment of every decode rather than as of the last event.
    /// <para>
    /// Precedence is override, then negotiation, then the head of the stated preference order. The
    /// last arm is what a server that never speaks CHARSET lands on: the app's first preference,
    /// normally UTF-8. It is emphatically <em>not</em> the interpreter's own unseeded
    /// <c>Encoding.UTF8</c> default (<c>TelnetStandardInterpreter.cs:46</c>) reached before this
    /// session's own decision — an override to a non-UTF-8 charset, or the head of a non-default
    /// <see cref="TelnetSessionOptions.CharsetOrder"/> — has had any say.
    /// </para>
    /// </summary>
    public SessionEncoding CurrentEncoding
    {
        get
        {
            if (_options.EncodingOverride is { } forced)
            {
                return new SessionEncoding(forced, EncodingSource.Override);
            }

            return Negotiated is { } negotiated
                ? new SessionEncoding(negotiated, EncodingSource.Negotiated)
                : new SessionEncoding(Fallback, EncodingSource.Assumed);
        }
    }

    /// <summary>
    /// What CHARSET has settled on, or null while it has not.
    /// <para>
    /// Two sources, because neither alone is both prompt and complete. <see cref="_negotiated"/> is
    /// what CHARSET's own callback handed us, and it is authoritative the instant negotiation
    /// completes — the library writes the interpreter's own <c>CurrentEncoding</c> <em>after</em> the
    /// callback and, as it turns out, after the read batch has already returned, so waiting for that
    /// would decode a whole batch of text with the old encoding. The interpreter's encoding is the
    /// second source and covers the direction the callback is not raised for (a server accepting the
    /// list we offered); the seed we planted is an instance nothing else can produce, so reference
    /// inequality there is exactly "something replaced it".
    /// </para>
    /// </summary>
    private Encoding? Negotiated
    {
        get
        {
            if (_negotiated is { } signalled)
            {
                return signalled;
            }

            return _interpreter is { } interpreter && _seeded is not null &&
                   !ReferenceEquals(interpreter.CurrentEncoding, _seeded)
                ? interpreter.CurrentEncoding
                : null;
        }
    }

    /// <summary>The head of the stated preference order — what is assumed when nothing negotiates.</summary>
    private Encoding Fallback =>
        _options.CharsetOrder is [var first, ..] ? first : Encoding.UTF8;

    public Func<TerminalCellSize?>? TerminalCellSizeProvider { get; set; }
    private TerminalQueryProtocol? _cellQueries;

    public ValueTask RefreshTerminalCellSizeAsync() =>
        IsConnected ? _cellQueries?.ReportCellSizeAsync() ?? ValueTask.CompletedTask : ValueTask.CompletedTask;

    public event EventHandler<TelnetOutputEventArgs>? OutputReceived;

    /// <summary>Raised when <see cref="CurrentEncoding"/> changes — in practice, when CHARSET settles.</summary>
    public event EventHandler<SessionEncodingEventArgs>? EncodingChanged;

    public event EventHandler<GmcpMessageEventArgs>? GmcpReceived;
    public event EventHandler<MsdpMessageEventArgs>? MsdpReceived;
    public event EventHandler<MsspReceivedEventArgs>? MsspReceived;
    public event EventHandler<SessionDisconnectedEventArgs>? Disconnected;
    public event EventHandler? MxpEnabled;
    public event EventHandler? MsdpEnabled;
    public event EventHandler? PuebloEnabled;
    public event EventHandler<bool>? MspChanged;

    /// <inheritdoc />
    public event EventHandler? ReceiveBatchEnded;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (_interpreter is not null)
        {
            throw new InvalidOperationException("Session is already connected.");
        }

        // Transport must be open before building: the interpreter emits initial negotiation
        // (e.g. WILL NAWS) during BuildAsync, which is written straight to the transport.
        await _transport.ConnectAsync(cancellationToken).ConfigureAwait(false);
        _msdpAgreed = false;
        _mxpOn = false;
        _serverEchoesInput = false;

        try
        {
            // The read loop is the library's (StartAsync), on our transport. OnStarting sets the fields every
            // callback reads before a byte is read, and Task.Run keeps the loop off the caller's context: the
            // library awaits without ConfigureAwait, and the caller is often the UI thread.
            _loopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var builder = ConfigureInterpreter();
            var loopToken = _loopCts.Token;
            _connection = await Task.Run(
                () => builder.StartAsync(_transport.ForTelnet(_options.ReceiveBufferSize), loopToken),
                CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // Building/wiring the interpreter failed after the socket opened; close it so we
            // don't leak a half-open connection, and stay in the not-connected state.
            var stopping = _cellQueries?.OnDisabledAsync() ?? ValueTask.CompletedTask;
            _cellQueries = null;
            _interpreter = null;
            _connection = null;
            _loopCts?.Dispose();
            _loopCts = null;
            _seeded = null;
            _negotiated = null;
            await _transport.CloseAsync().ConfigureAwait(false);
            await stopping.ConfigureAwait(false);
            throw;
        }

        _readLoop = WatchReadLoopAsync(_connection, _loopCts.Token);

        // Nothing else goes out from here. The interpreter's own opening WILL NAWS offers an option of
        // ours; what this client never sends is an IAC DO the server has not offered — see
        // UnsolicitedNegotiationTests for the login that paid for the rule.
    }

    private TelnetInterpreterBuilder ConfigureInterpreter()
    {
        _cellQueries = new TerminalQueryProtocol().WithCellSizeProvider(() =>
            TerminalCellSizeProvider?.Invoke() is { IsValid: true } size
                ? new TelnetNegotiationCore.Models.TerminalCellSize(size.Width, size.Height)
                : null);
        TelnetInterpreterBuilder builder = new TelnetInterpreterBuilder()
            .UseMode(TelnetInterpreter.TelnetMode.Client)
            .UseLogger(_logger)
            .WrapOutput(write => data => ObserveOutput(data, write))
            .OnStarting(OnStartingAsync)
            .OnInputProcessed(OnInputProcessedAsync)
            .OnSubmit(OnSubmitAsync)
            .AddPlugin(_cellQueries)
            // Who this client is, for every protocol in the library that names it.
            .WithClientIdentity(Identity())
            // Explicit defaults let NAWS observe negotiation completion, so an early pane report
            // is retained and sent on DO NAWS rather than silently discarded by the base plugin.
            .AddPlugin(new WindowSizeProtocol().OnNAWS(static (_, _) => ValueTask.CompletedTask))
            .AddPlugin<GMCPProtocol>().OnGMCPMessage(OnGmcpAsync).OnGMCPNegotiated(OnGmcpNegotiatedAsync)
            .AddPlugin<MSDPProtocol>().OnMSDPMessage(OnMsdpAsync)
            .AddPlugin<MSSPProtocol>().OnMSSP(OnMsspAsync).WithMSSPConfig(static () => new MSSPConfig())
            .AddPlugin(TerminalTypePlugin())
            // Answers a server's DO NEW-ENVIRON; offers nothing on its own (the unsolicited-negotiation rule).
            .AddPlugin<NewEnvironProtocol>().WithClientEnvironmentVariables(TelnetSessionOptions.MnesIdentity(_options.TerminalTypes))
            .AddPlugin<CharsetProtocol>().WithCharsetOrder(_options.CharsetOrder)
            .AddPlugin<EchoProtocol>().OnEchoStateChanged(enabled =>
            {
                _serverEchoesInput = enabled;
                return ValueTask.CompletedTask;
            })
            .AddPlugin<EORProtocol>().OnPrompt(OnPromptAsync)
            .AddPlugin<SuppressGoAheadProtocol>().OnPrompt(OnPromptAsync)
            .AddPlugin<PacketPatchProtocol>().OnPrompt(OnPromptAsync)
            .AddPlugin<MXPProtocol>().OnMXPEnabled(OnMxpEnabledAsync)
                .OnMxpSupportRequested(OnMxpSupportRequestedAsync).OnMxpVersionRequested(OnMxpVersionRequestedAsync)
            .AddPlugin<PuebloProtocol>().OnPuebloOffered(OnPuebloOfferedAsync).OnPuebloEnabled(OnPuebloEnabledAsync)
            .AddPlugin<MCCPProtocol>().OnCompressionEnabled(OnCompressionAsync)
            // MCP is in-band and the server opens it (#$#mcp version), so registering it sends nothing to a
            // server that never offers it. The library takes every MCP line out of the stream.
            .AddPlugin<MudClientProtocol>()
                .SupportsMcpPackage(MooEditing.SimpleEdit, MooEditing.Version, MooEditing.Version)
                .SupportsMcpPackage(MooEditing.VmooClient, MooEditing.Version, MooEditing.Version)
                .SupportsMcpPackage(MooEditing.AwnsStatus, MooEditing.Version, MooEditing.Version)
                .OnMcpMessage(MooEditing.SimpleEditContent, OnMooEditAsync)
                .OnMcpMessage(MooEditing.AwnsStatus, OnMcpStatusAsync)
                .OnMcpNegotiationComplete(OnMcpAgreedAsync);

        if (_options.PlaysMsp)
        {
            builder = builder.AddPlugin<MSPProtocol>()
                .OnMSPEnabled(() => OnMspChangedAsync(true))
                .OnMSPDisabled(() => OnMspChangedAsync(false));
        }

        // An idle keepalive, when the world asks for one: IAC NOP after the configured silence, so a
        // NAT or load balancer doesn't evict a connection that is merely quiet. It is filler traffic,
        // not a liveness probe — it proves our write succeeded, not that the server answered.
        if (_options.KeepaliveInterval is { } interval)
        {
            builder = builder.WithKeepAlive(interval);
        }

        return builder;
    }

    /// <summary>
    /// The library's start hook: runs after the opening negotiation is written and before anything is read, so no
    /// callback ever finds the interpreter unset or unseeded.
    /// </summary>
    private ValueTask OnStartingAsync(TelnetNegotiationCore.Connections.TelnetConnection connection)
    {
        _interpreter = connection.Interpreter;
        SeedInterpreterEncoding(connection.Interpreter);
        WireCharsetCallback(connection.Interpreter);
        _lastReported = CurrentEncoding;
        return ValueTask.CompletedTask;
    }

    /// <summary>After each read has been handled, its callbacks included.</summary>
    private ValueTask OnInputProcessedAsync(TelnetInterpreter interpreter)
    {
        ReceiveBatchEnded?.Invoke(this, EventArgs.Empty);

        // The second arm of charset observation: the direction whose callback the library
        // does not raise (see WireCharsetCallback). Cheap — a reference comparison — and
        // idempotent, so the arm that already fired mid-batch makes this a no-op.
        ReportEncodingIfChanged();
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Replaces the interpreter's unseeded <see cref="Encoding.UTF8"/> default
    /// (<c>TelnetStandardInterpreter.cs:46</c>) with what this session would otherwise assume, so
    /// nothing decodes against that default merely because negotiation hasn't happened yet —
    /// including the GMCP/MSDP/MSSP payloads and outbound bytes the library encodes for itself. A
    /// world pinned to a non-UTF-8 override is exactly the case this protects: without seeding, its
    /// bytes would decode as UTF-8 until CHARSET settles or forever on a server that never negotiates
    /// it. The library overwrites this the moment CHARSET settles.
    /// </summary>
    private void SeedInterpreterEncoding(TelnetInterpreter interpreter)
    {
        if (InterpreterEncodingProperty is null)
        {
            _logger.LogWarning(
                "TelnetInterpreter.CurrentEncoding is not writable; pre-negotiation GMCP/MSDP/MSSP payloads and "
                + "outbound bytes the library encodes for itself will decode/encode against its unseeded UTF-8 "
                + "default regardless of this session's own encoding decision. Ordinary output lines are "
                + "unaffected — OnSubmitAsync decodes those with this session's own CurrentEncoding.Encoding.");
            return;
        }

        // The override, when there is one, so the library's own encoding matches what this session
        // decodes with — otherwise a world pinned to Latin-1 would still send UTF-8 bytes.
        //
        // A *clone*, because the seed doubles as the marker for "nothing has negotiated yet" and that
        // test is reference identity. The order we state holds the platform provider's own instances
        // (it has to — see DefaultOrder), so seeding one of those directly would make a successful
        // negotiation of that same charset indistinguishable from the seed, and UTF-8 agreed by the
        // server would be reported as merely assumed. A clone behaves identically and is nobody else's.
        var seed = (Encoding)(_options.EncodingOverride ?? Fallback).Clone();
        InterpreterEncodingProperty.SetValue(interpreter, seed);
        _seeded = seed;
    }

    /// <summary>
    /// The terminal-type plugin, told what to answer with before the interpreter is built.
    /// <para>
    /// It has to be before: the plugin settles its answer list once, while the interpreter is built
    /// (<c>ConfigureStateMachine</c>), and a list given to it afterwards is never read. This session used to
    /// hand the list over after <c>BuildAsync</c>, so every server was told <c>UNKNOWN</c> and never heard
    /// this client's name over TTYPE.
    /// </para>
    /// </summary>
    private TerminalTypeProtocol TerminalTypePlugin()
    {
        var plugin = new TerminalTypeProtocol();
        if (_options.TerminalTypes is { Count: > 0 } types)
        {
            plugin.WithTerminalTypes(types.ToArray());
            TerminalTypesApplied = true;
        }

        return plugin;
    }

    /// <summary>
    /// The library's record of who this client is: its name, its version and the terminal type it renders as.
    /// The TTYPE list and the MNES variables are stated explicitly as well, so they say exactly what
    /// <see cref="TelnetSessionOptions.TerminalTypes"/> says; this is what any other part of the library reads.
    /// </summary>
    private ClientIdentity Identity()
    {
        var types = _options.TerminalTypes is { Count: > 0 } configured ? configured : TelnetSessionOptions.SharpMUTermTerminalTypes;
        var terminal = types.Count > 1 && !types[1].StartsWith("MTTS ", StringComparison.Ordinal) ? types[1] : null;
        return new ClientIdentity(GmcpHandshake.ClientName) { Version = GmcpHandshake.ClientVersion, TerminalType = terminal };
    }

    /// <summary>
    /// True once this session has successfully told the telnet layer what to answer TTYPE with. False
    /// when no types were configured, before connecting, or if the library's shape changed under us.
    /// </summary>
    public bool TerminalTypesApplied { get; private set; }

    /// <summary>
    /// Subscribes to CHARSET's own change callback, which fires <em>inside</em> the batch that
    /// completed the negotiation — so a line arriving after the handshake in the same read decodes
    /// with the newly agreed encoding rather than one batch late.
    /// <para>
    /// It only covers one of RFC 2066's two directions: TelnetNegotiationCore signals it when the
    /// server offers a list and we choose from it, but not when we offer and the server accepts, which
    /// updates the interpreter silently. <see cref="ReportEncodingIfChanged"/> after each read batch is
    /// the second arm that catches that one. (An <c>OnCharsetChange</c> on the accepted path is a good
    /// upstream PR; until then, both arms are needed and neither is redundant.)
    /// </para>
    /// </summary>
    private void WireCharsetCallback(TelnetInterpreter interpreter) =>
        interpreter.PluginManager?.GetPlugin<CharsetProtocol>()?.OnCharsetChange(encoding =>
        {
            _negotiated = encoding;
            ReportEncodingIfChanged();
            return ValueTask.CompletedTask;
        });

    private void ReportEncodingIfChanged()
    {
        var current = CurrentEncoding;
        if (current == _lastReported)
        {
            return;
        }

        _lastReported = current;
        _logger.LogInformation(
            "Text encoding is now {Encoding} ({Source}).", current.Name, current.Source);
        EncodingChanged?.Invoke(this, new SessionEncodingEventArgs(current));
    }

    /// <summary>
    /// The library's negotiation output, written as-is. It is also where this session learns MSDP was
    /// agreed: MSDP has no negotiated callback, and the library's <c>IAC DO MSDP</c> answer to a server's
    /// <c>WILL</c> is the moment it is. Only negotiation passes through here, never data, so the three bytes
    /// cannot be a literal in someone's text.
    /// </summary>
    private ValueTask ObserveOutput(ReadOnlyMemory<byte> data, Func<ReadOnlyMemory<byte>, ValueTask> write)
    {
        if (!_msdpAgreed && Contains(data.Span, [Iac, DoCommand, MsdpOption]))
        {
            _msdpAgreed = true;
            _logger.LogInformation("MSDP negotiated.");
            var transportWrite = write(data);
            MsdpEnabled?.Invoke(this, EventArgs.Empty);
            return transportWrite;
        }

        return write(data);
    }

    private const byte Iac = 255;
    private const byte DoCommand = 253;
    private const byte MsdpOption = 69;

    /// <summary>Whether this connection has agreed MSDP; reset on every connect.</summary>
    private volatile bool _msdpAgreed;

    private static bool Contains(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle) =>
        haystack.IndexOf(needle) >= 0;

    /// <summary>
    /// Introduces the client once GMCP is agreed — Mudlet's order, <c>Core.Hello</c> first. A failure here
    /// is logged and swallowed: a server that drops the handshake still has a working connection.
    /// </summary>
    private async ValueTask OnGmcpNegotiatedAsync(bool agreed)
    {
        if (!agreed || !_options.IntroduceOverGmcp || _interpreter is not { } interpreter)
        {
            return;
        }

        try
        {
            var gmcp = new GmcpClientSession((package, data) => interpreter.SendGMCPCommand(package, data));
            await gmcp.HelloAsync(GmcpHandshake.ClientName, GmcpHandshake.ClientVersion).ConfigureAwait(false);
            await gmcp.SetSupportsAsync(GmcpHandshake.Modules(_options.GmcpModules)).ConfigureAwait(false);

            // mudstd.frame asks the client to say its frames unasked, after connecting; a query is answered too.
            await gmcp.SendAsync(GmcpFrames.Support).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogWarning(ex, "Could not send the GMCP handshake.");
        }
    }

    private ValueTask OnSubmitAsync(byte[] bytes, Encoding? encoding, TelnetInterpreter interpreter)
    {
        // A newline-terminated line. Prefer the interpreter's own line bytes for the content, but
        // decode them with what this session has decided is in force — the interpreter's own encoding
        // is the negotiated one, and an override outranks that.
        var text = CurrentEncoding.Encoding.GetString(bytes);
        Emit(text, isPrompt: false);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// A GA, EOR or inferred boundary: the partial line the interpreter just handed over is the prompt.
    /// <para>
    /// Read from <c>LastPromptBytes</c>, which the library sets on the read loop before raising this, rather
    /// than from a copy of every byte. A copy also held the lines the library consumes — an MCP message, a
    /// Pueblo hello — since nothing marks where those end, and a boundary straight after one printed it.
    /// </para>
    /// </summary>
    private ValueTask OnPromptAsync()
    {
        if (_interpreter?.LastPromptBytes is { Length: > 0 } bytes)
        {
            Emit(CurrentEncoding.Encoding.GetString(bytes.Span), isPrompt: true);
        }

        return ValueTask.CompletedTask;
    }

    private void Emit(string text, bool isPrompt) =>
        OutputReceived?.Invoke(this, new TelnetOutputEventArgs(text, isPrompt));

    private ValueTask OnGmcpAsync((string Package, string Json) message)
    {
        GmcpReceived?.Invoke(this, new GmcpMessageEventArgs(message.Package, message.Json));
        return ValueTask.CompletedTask;
    }

    private ValueTask OnMsdpAsync(TelnetInterpreter interpreter, string json)
    {
        MsdpReceived?.Invoke(this, new MsdpMessageEventArgs(json));
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The library's MSSP callback: one report per <c>IAC SB MSSP … IAC SE</c>, carrying
    /// <c>MSSPConfig.Variables</c> — every variable the server sent, with every value of every array,
    /// in wire order. <see cref="MsspData.From"/> turns that into the shape this application reads.
    /// </summary>
    private ValueTask OnMsspAsync(MSSPConfig config)
    {
        var report = MsspData.From(config.Variables);
        _logger.LogInformation(
            "MSSP: {Count} variables from {Name}.", report.Count, report.Name ?? "an unnamed server");
        MsspReceived?.Invoke(this, new MsspReceivedEventArgs(report));
        return ValueTask.CompletedTask;
    }

    private ValueTask OnCompressionAsync(int version, bool enabled)
    {
        _logger.LogInformation("MCCP{Version} compression {State}.", version, enabled ? "enabled" : "disabled");
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The server's Pueblo hello: answered with <c>PUEBLOCLIENT</c> unless the world says otherwise or the server
    /// has agreed MXP. The hello is consumed by the library.
    /// <para>
    /// "Agreed" is the option (<see cref="MXPProtocol.IsMXPActive"/>, set on the server's <c>WILL MXP</c>), not
    /// MXP mode starting (<see cref="_mxpOn"/>, set at the server's start marker). SharpMUSH offers both: it says
    /// <c>WILL MXP</c>, then the hello in its banner, then starts MXP once our <c>DO</c> arrives. Waiting for
    /// the marker answered the hello in between, the server switched the connection to Pueblo, and its MXP
    /// pictures never arrived.
    /// </para>
    /// </summary>
    private async ValueTask OnPuebloOfferedAsync()
    {
        if (!_options.AnnouncePueblo || _mxpOn || Mxp is { IsMXPActive: true }
            || _interpreter?.PluginManager?.GetPlugin<PuebloProtocol>() is not { } pueblo)
        {
            _logger.LogInformation("The server offered Pueblo; not announcing (content format or MXP).");
            return;
        }

        try
        {
            await pueblo.AnnounceAsync(TelnetSessionOptions.PuebloVersion).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogWarning(ex, "Could not answer the server's Pueblo hello.");
        }
    }

    /// <summary>The server's Pueblo start sequence, consumed by the library like the hello.</summary>
    private ValueTask OnPuebloEnabledAsync(PuebloClient client)
    {
        _logger.LogInformation("Pueblo negotiated.");
        PuebloEnabled?.Invoke(this, EventArgs.Empty);
        return ValueTask.CompletedTask;
    }

    private volatile bool _mxpOn;

    private MXPProtocol? Mxp => _interpreter?.PluginManager?.GetPlugin<MXPProtocol>();

    /// <summary>
    /// A server's <c>&lt;SUPPORT&gt;</c>. Once MXP mode has started the library takes the line out of the
    /// stream and sends nothing unless asked to, so <see cref="SharpMUTerm.Core.Text.MarkupLineParser"/> never sees it. Left unanswered, a
    /// server that waits for the reply (SharpMUSH does) records that this client renders none of the tags it
    /// asked about, and sends a picture's address as text instead of an <c>&lt;IMAGE&gt;</c>.
    /// </summary>
    private async ValueTask OnMxpSupportRequestedAsync(IReadOnlyList<string> asked)
    {
        if (Mxp is not { } mxp)
        {
            return;
        }

        var (supported, unsupported) = MxpClientSupport.AnswerSupport(asked);
        try
        {
            await mxp.SendSupportsAsync(supported, unsupported).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogWarning(ex, "Could not answer the server's MXP SUPPORT request.");
        }
    }

    /// <summary>A server's <c>&lt;VERSION&gt;</c>, taken out of the stream by the library like <c>&lt;SUPPORT&gt;</c>.</summary>
    private async ValueTask OnMxpVersionRequestedAsync()
    {
        if (Mxp is not { } mxp)
        {
            return;
        }

        try
        {
            await mxp.SendVersionAsync(new MxpVersion(
                MxpClientSupport.MxpRevision, MxpClientSupport.StyleVersion, MxpClientSupport.ClientName, MxpClientSupport.ClientVersion, Registered: null))
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogWarning(ex, "Could not answer the server's MXP VERSION request.");
        }
    }

    // ----- MCP ----------------------------------------------------------------------

    private MudClientProtocol? Mcp => _interpreter?.PluginManager?.GetPlugin<MudClientProtocol>();

    /// <summary>The latest window size reported, held so a MOO that agrees screensize after NAWS still hears it.</summary>
    private (int Width, int Height)? _screenSize;

    /// <inheritdoc />
    public event EventHandler<MooEdit>? MooEditReceived;

    /// <inheritdoc />
    public event EventHandler<string>? McpStatusReceived;

    private bool Agreed(string package) => Mcp?.Agreed.ContainsKey(package) == true;

    /// <summary>
    /// <c>dns-org-mud-moo-simpleedit-content</c>. The library has already checked the key, so this is the
    /// server's and not a line a player typed. One without a reference cannot be saved and is dropped.
    /// </summary>
    private ValueTask OnMooEditAsync(McpMessage message)
    {
        if (message.Value("reference") is not { Length: > 0 } reference)
        {
            _logger.LogDebug("Dropping a simpleedit message with no reference.");
            return ValueTask.CompletedTask;
        }

        var edit = new MooEdit(
            reference,
            message.Value("name") is { Length: > 0 } name ? name : reference,
            message.Value("type") is { Length: > 0 } type ? type : MooEditing.StringList,
            message.Lines("content"));
        MooEditReceived?.Invoke(this, edit);
        return ValueTask.CompletedTask;
    }

    private ValueTask OnMcpStatusAsync(McpMessage message)
    {
        McpStatusReceived?.Invoke(this, message.Value("text") ?? string.Empty);
        return ValueTask.CompletedTask;
    }

    /// <summary>Once the packages are settled: tell a MOO that speaks vmoo-client who this is and how wide.</summary>
    private async ValueTask OnMcpAgreedAsync(IReadOnlyDictionary<string, McpVersion> agreed)
    {
        if (!agreed.ContainsKey(MooEditing.VmooClient) || Mcp is not { } mcp)
        {
            return;
        }

        try
        {
            await mcp.SendAsync(
                MooEditing.VmooClientInfo,
                ("name", GmcpHandshake.ClientName),
                ("text-version", GmcpHandshake.ClientVersion),
                ("internal-version", "0")).ConfigureAwait(false);
            if (_screenSize is { } size)
            {
                await SendScreenSizeAsync(mcp, size).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogWarning(ex, "Could not send the MCP client information.");
        }
    }

    private static ValueTask SendScreenSizeAsync(MudClientProtocol mcp, (int Width, int Height) size) =>
        mcp.SendAsync(
            MooEditing.VmooClientScreenSize,
            ("cols", size.Width.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("rows", size.Height.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <inheritdoc />
    public async ValueTask SendMooEditAsync(MooEdit edit, IReadOnlyList<string> lines)
    {
        if (Mcp is not { } mcp || !Agreed(MooEditing.SimpleEdit))
        {
            throw new InvalidOperationException("The server has not agreed MOO editing on this connection.");
        }

        await mcp.SendMultilineAsync(
            MooEditing.SimpleEditSet,
            [("reference", edit.Reference), ("type", edit.Type)],
            ("content", lines.ToArray())).ConfigureAwait(false);
    }

    private ValueTask OnMxpEnabledAsync()
    {
        _mxpOn = true;
        _logger.LogInformation("MXP negotiated.");
        MxpEnabled?.Invoke(this, EventArgs.Empty);
        return ValueTask.CompletedTask;
    }

    private ValueTask OnMspChangedAsync(bool active)
    {
        _logger.LogInformation(active ? "MSP negotiated." : "MSP withdrawn.");
        MspChanged?.Invoke(this, active);
        return ValueTask.CompletedTask;
    }

    private async Task WatchReadLoopAsync(
        TelnetNegotiationCore.Connections.TelnetConnection connection, CancellationToken stopping)
    {
        Exception? error = null;
        try
        {
            // Completes when the server closes or the loop is cancelled; faults when the transport or a
            // callback fails.
            await connection.Completion.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // graceful shutdown
        }
        catch (Exception) when (stopping.IsCancellationRequested)
        {
            // This side is disconnecting: closing a WebSocket under a read fails that read, which is the close
            // asked for and not a fault.
        }
        catch (Exception ex)
        {
            error = ex;
            _logger.LogError(ex, "Telnet receive loop faulted.");
        }
        finally
        {
            RaiseDisconnected(error);
        }
    }

    /// <summary>
    /// Sends one line to the world.
    /// <para>
    /// <b>The terminator is the library's, not ours.</b> <c>TelnetInterpreter.SendAsync</c> is a
    /// <em>line</em> send: it appends the line ending itself. Adding <c>\r\n</c> here as well put
    /// <c>&lt;text&gt;\r\n\r\n</c> on the wire for every line this client has ever sent — a spurious
    /// empty command after each real one. On a MU* connect screen that empty line is a command like any
    /// other, and the servers that redisplay their banner for an unrecognised one did so on every single
    /// connect: the doubled welcome screen in the transcripts is this bug, not the server's.
    /// </para>
    /// <para>
    /// It is bytes rather than a string because the encoding is this session's decision and not the
    /// interpreter's (see <see cref="CurrentEncoding"/>), and it goes through <see cref="SendAsync"/> so
    /// the library still escapes a literal <c>IAC</c> in user text as data.
    /// </para>
    /// </summary>
    public ValueTask SendLineAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = CurrentEncoding.Encoding.GetBytes(text);
        return SendAsync(bytes, cancellationToken);
    }

    public ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var interpreter = _interpreter ?? throw new InvalidOperationException("Session is not connected.");
        return interpreter.SendAsync(data.ToArray());
    }

    public ValueTask SendGmcpAsync(string package, string json, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var interpreter = _interpreter ?? throw new InvalidOperationException("Session is not connected.");
        return interpreter.SendGMCPCommand(package, json ?? string.Empty);
    }

    public ValueTask SendMsdpAsync(string variable, string value, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var interpreter = _interpreter ?? throw new InvalidOperationException("Session is not connected.");
        return interpreter.SendMSDPCommand(variable, value ?? string.Empty);
    }

    public ValueTask SetWindowSizeAsync(int width, int height)
    {
        var interpreter = _interpreter ?? throw new InvalidOperationException("Session is not connected.");
        var protocol = interpreter.PluginManager?.GetPlugin<NAWSProtocol>() as WindowSizeProtocol
            ?? throw new InvalidOperationException("Window size protocol is not configured.");
        var changed = _screenSize != (width, height);
        _screenSize = (width, height);
        return changed && Agreed(MooEditing.VmooClient) && Mcp is { } mcp
            ? ReportBothAsync(protocol, mcp, width, height)
            : protocol.ReportAsync(width, height);
    }

    private static async ValueTask ReportBothAsync(WindowSizeProtocol protocol, MudClientProtocol mcp, int width, int height)
    {
        await protocol.ReportAsync(width, height).ConfigureAwait(false);
        await SendScreenSizeAsync(mcp, (width, height)).ConfigureAwait(false);
    }

    public async Task DisconnectAsync()
    {
        // Disable queued replies immediately, but close transport before awaiting an active socket write.
        var stopping = _cellQueries?.OnDisabledAsync() ?? ValueTask.CompletedTask;
        _cellQueries = null;
        if (_loopCts is not null)
        {
            await _loopCts.CancelAsync().ConfigureAwait(false);
        }

        await _transport.CloseAsync().ConfigureAwait(false);
        await stopping.ConfigureAwait(false);

        if (_readLoop is not null)
        {
            try
            {
                await _readLoop.ConfigureAwait(false);
            }
            catch
            {
                // already reported via Disconnected
            }
        }

        // Dispose and clear the interpreter here (not in DisposeAsync, which calls this first
        // and would then see it already null) so no interpreter leaks per disconnect/reconnect,
        // and so the "not connected" send guards observe the disconnected state.
        // The connection owns the interpreter and disposes it.
        var connection = _connection;
        _connection = null;
        _interpreter = null;
        _seeded = null;
        _negotiated = null;
        if (connection is not null)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }

        RaiseDisconnected(null);
    }

    private void RaiseDisconnected(Exception? error)
    {
        if (Interlocked.Exchange(ref _disconnected, 1) != 0)
        {
            return;
        }

        Disconnected?.Invoke(this, new SessionDisconnectedEventArgs(error));
    }

    public async ValueTask DisposeAsync()
    {
        // DisconnectAsync disposes and clears the interpreter.
        await DisconnectAsync().ConfigureAwait(false);
        _loopCts?.Dispose();
        await _transport.DisposeAsync().ConfigureAwait(false);
    }
}
