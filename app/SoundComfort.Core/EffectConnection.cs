// SoundComfort - connection from the app to the audio effect running in audiodg.exe.
// Copyright (c) icscodesings. All rights reserved.
using System.IO.MemoryMappedFiles;
using System.Runtime.Versioning;

namespace SoundComfort.Core;

public enum EffectState
{
    /// <summary>The shared block does not exist: no audio has played since the effect was installed, or it is not installed.</summary>
    Waiting,
    /// <summary>The effect is processing audio right now.</summary>
    Active,
    /// <summary>The effect is loaded but has not processed audio for a while (nothing is playing).</summary>
    Idle,
}

public interface IEffectConnection : IDisposable
{
    EffectState State { get; }
    bool TryReadMeters(out SharedMeters meters);
    void Send(AudioSettings settings);
}

/// <summary>Opens the named mapping created by the effect and reconnects automatically.</summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class EffectConnection : IEffectConnection
{
    private MemoryMappedFile? _file;
    private MemoryMappedViewAccessor? _view;
    private byte* _pointer;
    private SharedBlockAccess? _access;
    private DateTime _nextAttempt = DateTime.MinValue;
    private AudioSettings? _pending;

    public EffectState State
    {
        get
        {
            if (!EnsureOpen()) return EffectState.Waiting;
            if (_access!.TryReadMeters(out var m) && m.LastUpdateMs > 0 &&
                (ulong)Environment.TickCount64 - m.LastUpdateMs < 1500 && _access.ActiveInstances > 0)
                return EffectState.Active;
            return EffectState.Idle;
        }
    }

    public bool TryReadMeters(out SharedMeters meters)
    {
        meters = default;
        return EnsureOpen() && _access!.TryReadMeters(out meters);
    }

    public void Send(AudioSettings settings)
    {
        _pending = settings;
        if (EnsureOpen()) _access!.WriteSettings(SharedSettings.From(settings));
    }

    private bool EnsureOpen()
    {
        if (_access is not null && _access.IsValid) return true;
        if (DateTime.UtcNow < _nextAttempt) return false;
        _nextAttempt = DateTime.UtcNow.AddSeconds(1);
        Close();
        try
        {
            try { _file = MemoryMappedFile.OpenExisting(SharedBlock.Name, MemoryMappedFileRights.ReadWrite); }
            catch (FileNotFoundException) { _file = MemoryMappedFile.OpenExisting(SharedBlock.LocalName, MemoryMappedFileRights.ReadWrite); }
            _view = _file.CreateViewAccessor(0, SharedBlock.Size, MemoryMappedFileAccess.ReadWrite);
            _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _pointer);
            _pointer += _view.PointerOffset;
            _access = new SharedBlockAccess(_pointer);
            if (!_access.IsValid) { Close(); return false; }
            // The effect started after us: push the current settings right away.
            if (_pending is not null) _access.WriteSettings(SharedSettings.From(_pending));
            return true;
        }
        catch (Exception e) when (e is FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            Close();
            return false;
        }
    }

    private void Close()
    {
        _access = null;
        if (_view is not null)
        {
            if (_pointer != null) _view.SafeMemoryMappedViewHandle.ReleasePointer();
            _view.Dispose();
        }
        _pointer = null;
        _view = null;
        _file?.Dispose();
        _file = null;
    }

    public void Dispose() => Close();
}
