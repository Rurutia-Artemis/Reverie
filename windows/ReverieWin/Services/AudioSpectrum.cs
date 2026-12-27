using NAudio.Dsp;
using NAudio.Wave;
using System;
using System.Collections.Generic;

namespace ReverieWin.Services;

/// <summary>
/// Upstream AudioSpectrum.swift adapted for Windows. The mac version uses a Core Audio process
/// tap (macOS 14.2+) to listen only to the playing player; Windows has no equivalent public API
/// in this project, so we listen to the default output device via WASAPI loopback while the
/// whitelisted music player is playing (no microphone, nothing recorded to disk).
/// Same analysis as upstream: 2048-point FFT ~30 times a second, 40 Hz–14 kHz split into 44
/// log-spaced bars, averaged magnitude → dB (-58…-8 mapped to 0…1), fast attack / slow release.
/// </summary>
public sealed class AudioSpectrum : IDisposable
{
    public const int Bars = 44;
    private const int N = 2048;
    private const int Log2N = 11; // log2(2048)

    private readonly object _lock = new();
    private readonly float[] _window = new float[N];
    private readonly List<float> _ring = new();
    private readonly float[] _smooth = new float[Bars];
    private readonly Complex[] _fft = new Complex[N];
    private readonly double[] _mags = new double[N / 2];
    private float[] _levels = Array.Empty<float>();
    private WasapiLoopbackCapture? _capture;
    private DateTime _lastPublish = DateTime.MinValue;
    private int _channels = 2;
    private int _bitsPerSample = 32;
    private bool _isFloat;
    private int _rate = 48000;

    public event Action<float[]>? LevelsChanged;

    public float[] Levels
    {
        get { lock (_lock) return _levels; }
    }

    public AudioSpectrum()
    {
        // Hann window (vDSP_hann_window NORM equivalent up to a constant that cancels in the dB mapping).
        for (int i = 0; i < N; i++)
            _window[i] = 0.5f * (1 - (float)Math.Cos(2 * Math.PI * i / (N - 1)));
    }

    public void Start()
    {
        WasapiLoopbackCapture? failed = null;
        lock (_lock)
        {
            if (_capture is not null) return;
            try
            {
                var capture = _capture = new WasapiLoopbackCapture();
                var fmt = capture.WaveFormat;
                _channels = Math.Max(1, fmt.Channels);
                _bitsPerSample = fmt.BitsPerSample;
                _isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat;
                _rate = fmt.SampleRate;
                capture.DataAvailable += OnDataAvailable;
                capture.RecordingStopped += OnRecordingStopped;
                capture.StartRecording();
                _ring.Clear();
                Array.Clear(_smooth, 0, _smooth.Length);
                _lastPublish = DateTime.MinValue;
            }
            catch
            {
                failed = _capture;
                _capture = null;
            }
        }
        if (failed != null) Release(failed);
    }

    public void Stop()
    {
        Detach(null);
    }

    public void Dispose() => Stop();

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (sender is WasapiLoopbackCapture stopped) Detach(stopped);
    }

    private void Detach(WasapiLoopbackCapture? stopped)
    {
        WasapiLoopbackCapture? capture;
        bool changed;
        lock (_lock)
        {
            if (stopped != null && !ReferenceEquals(_capture, stopped)) return;
            capture = _capture;
            _capture = null;
            changed = _levels.Length > 0;
            _levels = Array.Empty<float>();
            _ring.Clear();
            Array.Clear(_smooth);
        }
        // A dropped output can raise RecordingStopped on the capture thread.
        // Dispose may join that thread, so never do so from its own callback.
        if (capture != null)
        {
            if (stopped == null) Release(capture);
            else _ = Task.Run(() => Release(capture));
        }
        if (changed) LevelsChanged?.Invoke(Array.Empty<float>());
    }

    private void Release(WasapiLoopbackCapture capture)
    {
        capture.DataAvailable -= OnDataAvailable;
        capture.RecordingStopped -= OnRecordingStopped;
        try { capture.StopRecording(); } catch { }
        try { capture.Dispose(); } catch { }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        try
        {
            int bps = _isFloat ? 4 : _bitsPerSample / 8;
            if (bps <= 0) return;
            int frameBytes = bps * _channels;
            if (frameBytes <= 0) return;
            int frames = e.BytesRecorded / frameBytes;
            if (frames <= 0) return;
            var data = e.Buffer;
            bool analyze = false;
            lock (_lock)
            {
                if (!ReferenceEquals(_capture, sender)) return;
                for (int f = 0; f < frames; f++)
                {
                    float s = 0;
                    int baseIdx = f * frameBytes;
                    for (int c = 0; c < _channels; c++)
                        s += ReadSample(data, baseIdx + c * bps);
                    s /= _channels;
                    _ring.Add(s);
                }
                if (_ring.Count > N * 2) _ring.RemoveRange(0, _ring.Count - N * 2);
                var now = DateTime.UtcNow;
                if (_ring.Count >= N && (now - _lastPublish).TotalSeconds > 1.0 / 30)
                {
                    _lastPublish = now;
                    analyze = true;
                }
                if (analyze) AnalyzeLocked();
            }
            if (analyze)
            {
                float[] snapshot;
                lock (_lock) snapshot = _levels;
                if (snapshot.Length > 0) LevelsChanged?.Invoke(snapshot);
            }
        }
        catch
        {
            // An audio glitch must never take the device capture down.
        }
    }

    private float ReadSample(byte[] data, int offset)
    {
        if (_isFloat)
            return BitConverter.ToSingle(data, offset);
        if (_bitsPerSample == 16)
            return BitConverter.ToInt16(data, offset) / 32768f;
        if (_bitsPerSample == 24)
        {
            int v = data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16);
            if ((v & 0x800000) != 0) v |= unchecked((int)0xFF000000);
            return v / 8388608f;
        }
        if (_bitsPerSample == 32)
            return BitConverter.ToInt32(data, offset) / 2147483648f;
        return 0;
    }

    private void AnalyzeLocked()
    {
        int start = _ring.Count - N;
        for (int i = 0; i < N; i++)
        {
            _fft[i].X = _ring[start + i] * _window[i];
            _fft[i].Y = 0;
        }
        FastFourierTransform.FFT(true, Log2N, _fft);

        // vDSP's real FFT (vDSP_fft_zrip) magnitudes are 2× a plain DFT; keep that scale so the
        // upstream `avg = sum / n * 4` calibration lands in the same dB range.
        for (int k = 0; k < N / 2; k++)
            _mags[k] = Math.Sqrt(_fft[k].X * _fft[k].X + _fft[k].Y * _fft[k].Y) * 2.0 * N;

        double binHz = _rate / (double)N;
        double lo = 40.0, hi = Math.Min(14000.0, _rate / 2.0 - binHz);
        var outLevels = new float[Bars];
        for (int b = 0; b < Bars; b++)
        {
            double f0 = lo * Math.Pow(hi / lo, b / (double)Bars);
            double f1 = lo * Math.Pow(hi / lo, (b + 1) / (double)Bars);
            int i0 = Math.Max(1, (int)(f0 / binHz));
            int i1 = Math.Max(i0 + 1, (int)(f1 / binHz));
            int k1 = Math.Min(i1, N / 2);
            double sum = 0;
            for (int k = i0; k < k1; k++) sum += _mags[k];
            double avg = sum / Math.Max(1, k1 - i0) / N * 4.0;
            double db = 20.0 * Math.Log10(Math.Max(avg, 1e-7));
            float v = (float)Math.Clamp((db + 58.0) / 50.0, 0.0, 1.0);
            // Upstream: fast attack, slow release.
            _smooth[b] = v > _smooth[b] ? v * 0.75f + _smooth[b] * 0.25f : _smooth[b] * 0.82f + v * 0.18f;
            outLevels[b] = _smooth[b];
        }
        _levels = outLevels;
    }
}
