using SharpMUTerm.Core.Diagnostics;
using SharpMUTerm.Core.Media;
using SharpMUTerm.Core.Session;
using static SharpMUTerm.Tui.MarkupText;

namespace SharpMUTerm.Tui;

/// <summary>
/// Game sound: each connection's <see cref="MediaQueue"/>, fed by its MCMP commands, played on the host's audio
/// device. The device is opened the first time a game asks for something, never at start, so a client that
/// is never sent a sound never touches the sound system.
/// </summary>
internal sealed partial class SharpMUTermApp
{
    /// <summary>Where sound files are kept: memory-only (nothing fetched) unless <c>Program</c> hands it a folder.</summary>
    private readonly MediaCache _media;

    /// <summary>Each connection's queue, made on its first media command.</summary>
    private readonly Dictionary<WorldSession, MediaQueue> _queues = new();

    private IAudioOutput? _audio;

    private bool _audioOpened;

    /// <summary>⌃P ▸ Mute sound. For this run only: a mute is for the next few minutes, not a setting.</summary>
    private bool _muted;

    /// <summary>Whether this client can play sound at all: the host has a device to offer.</summary>
    private bool CanPlaySound => Host.Audio is not null;

    /// <summary>The status row's mute cell while muted.</summary>
    internal const string MutedCell = "♪ muted";

    /// <summary>Test seam: the queue a session's media goes to, or null before its first command.</summary>
    internal MediaQueue? MediaQueueFor(WorldSession session) => _queues.GetValueOrDefault(session);

    internal bool Muted => _muted;

    private void StartSound(WorldSession session)
    {
        session.PlaysMedia = CanPlaySound && _config.Sound.Enabled;
        session.MediaReceived += (_, command) => OnUiThread(() => OnMedia(session, command));
        session.SoundRequested += (_, file) => OnUiThread(() => PlayTriggerSound(session, file));
        session.StateChanged += (_, e) =>
        {
            if (e.State is ConnectionState.Disconnected or ConnectionState.Faulted)
            {
                OnUiThread(() => MediaQueueFor(session)?.Stop(MediaFilter.All));
            }
        };
    }

    private void OnMedia(WorldSession session, MediaCommand command)
    {
        if (QueueFor(session) is { } queue)
        {
            queue.Apply(command);
            return;
        }

        // Nothing plays — no device, or sound is off — so a caption is the only thing a sound can be.
        if (command is MediaCommand.Play play && _config.Sound.Captions)
        {
            Caption(session, play.Request);
        }
    }

    /// <summary>
    /// Plays a matched trigger's sound (<see cref="SharpMUTerm.Core.Automation.TriggerActions.Sound"/>). It is the player's
    /// own sound, not the game's, so F7's <c>game sound</c> switch does not silence it; the master and sound levels and ⌃P ▸
    /// Mute do. The same file asked for again while it plays starts over rather than piling up, so a burst of matching
    /// lines is one sound. A file that cannot be found or played is said once a run in the message log.
    /// </summary>
    private void PlayTriggerSound(WorldSession session, string source)
    {
        if (_muted)
        {
            return;
        }

        switch (StartTriggerSound(source))
        {
            case (null, { } problem):
                SoundProblem(session, source, problem);
                break;
            case ({ } path, null) when _config.Sound.Captions:
                Caption(session, new MediaRequest(path));
                break;
        }
    }

    /// <summary>
    /// The settings window's Play beside a trigger's sound: the same file at the same level a match would play it, said on
    /// the status row when it cannot be.
    /// </summary>
    private void PreviewTriggerSound(string source)
    {
        if (_muted)
        {
            Notice("muted: ⌃P ▸ Unmute sound to hear it.", MessageSeverity.Info, source: SharpMUTerm.Client.Chrome.NoticeModel.Sources.Sound);
            return;
        }

        if (StartTriggerSound(source) is (null, { } problem))
        {
            Notice($"{TriggerSound.Caption(source)} not played — {problem}.", MessageSeverity.Info, source: SharpMUTerm.Client.Chrome.NoticeModel.Sources.Sound);
        }
    }

    /// <summary>
    /// Starts a trigger sound: what it played (a path, or a built-in sound's name), or why it did not (null and null when
    /// there is no device).
    /// </summary>
    private (string? Path, string? Problem) StartTriggerSound(string source)
    {
        var builtIn = BuiltInSounds.Find(source);
        string key;
        if (builtIn is not null)
        {
            key = builtIn;
        }
        else if (TriggerSound.Problem(source, mustExist: false) is not null || TriggerSound.Resolve(source) is not { } path)
        {
            return (null, "it is not a built-in sound or a full path to a sound file");
        }
        else if (!File.Exists(path))
        {
            return (null, "there is no file there");
        }
        else
        {
            key = path;
        }

        if (OpenAudio() is not { } output)
        {
            return (key, null);
        }

        if (_triggerVoices.Remove(key, out var playing))
        {
            playing.Dispose();
        }

        var start = new AudioStart(TriggerSoundVolume(), 1, TimeSpan.Zero, null, TimeSpan.Zero, TimeSpan.Zero);
        var voice = builtIn is null
            ? output.Play(key, start)
            : BuiltInSounds.Open(builtIn) is { } sound ? output.Play(sound, builtIn + BuiltInSounds.Extension, start) : null;
        if (voice is null)
        {
            return (null, "it could not be played");
        }

        _triggerVoices[key] = voice;
        voice.Ended += (_, _) => OnUiThread(() =>
        {
            if (_triggerVoices.TryGetValue(key, out var current) && ReferenceEquals(current, voice))
            {
                _triggerVoices.Remove(key);
            }
        });
        return (key, null);
    }

    /// <summary>Says once a run that a trigger's sound could not be played, in the message log.</summary>
    private void SoundProblem(WorldSession session, string source, string problem)
    {
        if (_soundProblems.Add(source))
        {
            _messages.Record(_time.GetUtcNow(), MessageSeverity.Info,
                $"trigger sound {TriggerSound.Caption(source)} not played — {problem}", SessionTitle(session));
        }
    }

    /// <summary>The trigger sounds playing, by file: one voice a file, so a repeat restarts it.</summary>
    private readonly Dictionary<string, IAudioVoice> _triggerVoices = new(StringComparer.Ordinal);

    /// <summary>The trigger sounds already said not to play this run.</summary>
    private readonly HashSet<string> _soundProblems = new(StringComparer.Ordinal);

    /// <summary>Test seam: how many trigger sounds are playing.</summary>
    internal int TriggerSoundsPlaying => _triggerVoices.Count;

    private MediaQueue? QueueFor(WorldSession session)
    {
        if (_queues.TryGetValue(session, out var queue))
        {
            return queue;
        }

        if (!_config.Sound.Enabled || OpenAudio() is not { } output)
        {
            return null;
        }

        queue = new MediaQueue(output, _media, $"{session.World.Host}:{session.World.Port}", _time)
        {
            Post = OnUiThread,
            Mix = _config.Sound.Mix(_muted),
            Download = session.World.DownloadMedia,
        };
        queue.Started += (_, request) =>
        {
            if (_config.Sound.Captions)
            {
                Caption(session, request);
            }
        };
        queue.Failed += (_, failure) =>
            _messages.Record(_time.GetUtcNow(), MessageSeverity.Info, $"sound {failure.Request.Name} not played — {failure.Problem}", SessionTitle(session));
        _queues[session] = queue;
        return queue;
    }

    private IAudioOutput? OpenAudio()
    {
        if (!_audioOpened)
        {
            _audioOpened = true;
            _audio = Host.Audio?.Invoke();
            if (CanPlaySound && _audio is null)
            {
                Notice("no device could be opened; game sound is captions only.", MessageSeverity.Info, source: SharpMUTerm.Client.Chrome.NoticeModel.Sources.Sound);
            }
        }

        return _audio;
    }

    /// <summary>A dim <c>♪ caption</c> row in the session's window. Chrome: it is the client's line, not the game's.</summary>
    private void Caption(WorldSession session, MediaRequest request)
    {
        if (_sessionWindows.TryGetValue(session, out var windowId))
        {
            AppendWindowLine(windowId, $"[dim]♪ {Escape(Snippet(request.CaptionText))}[/]", StampNow());
        }
    }

    /// <summary>Re-applies the F7 levels and the mute to every queue; a level edit is heard at once.</summary>
    private void ApplySoundMix()
    {
        foreach (var (session, queue) in _queues)
        {
            queue.Mix = _config.Sound.Mix(_muted);
            queue.Download = session.World.DownloadMedia;
            if (!_config.Sound.Enabled)
            {
                queue.Stop(MediaFilter.All);
            }
        }

        foreach (var voice in _triggerVoices.Values)
        {
            voice.SetVolume(TriggerSoundVolume());
        }
    }

    /// <summary>A trigger sound's level: master × sound, never the world's game-sound switch.</summary>
    private float TriggerSoundVolume() =>
        Math.Clamp(_config.Sound.MasterVolume, 0, 100) / 100f * Math.Clamp(_config.Sound.SoundVolume, 0, 100) / 100f;

    private void SetMuted(bool muted)
    {
        _muted = muted;
        ApplySoundMix();
        if (muted)
        {
            foreach (var voice in _triggerVoices.Values)
            {
                voice.Dispose();
            }

            _triggerVoices.Clear();
        }

        Notice(muted ? "muted." : "on.", MessageSeverity.Info, source: SharpMUTerm.Client.Chrome.NoticeModel.Sources.Sound);
        RefreshStatusBar();
    }

    private void StopSound(WorldSession session)
    {
        if (_queues.Remove(session, out var queue))
        {
            queue.Dispose();
        }
    }

    private void DisposeSound()
    {
        foreach (var queue in _queues.Values)
        {
            queue.Dispose();
        }

        _queues.Clear();
        foreach (var voice in _triggerVoices.Values)
        {
            voice.Dispose();
        }

        _triggerVoices.Clear();
        (_audio as IDisposable)?.Dispose();
        _audio = null;
    }
}
