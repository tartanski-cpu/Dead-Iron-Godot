using System;

namespace DeadIron.Sound;

/// <summary>
/// The few pieces of the browser's Web Audio that the truck's sound is built from, each by the
/// formulas of the Web Audio specification (and Chromium's way of rendering them where the
/// specification leaves a choice), so the web game's sound graph can be carried across node for
/// node and sound the same: no Godot bus effects in it.
///
/// Everything runs in blocks of 128 frames, the browser's render quantum. Only what the truck's
/// sound uses is here: `setTargetAtTime`, the biquad filter's types, a looping buffer source,
/// an oscillator, and the equal-power panner with inverse distance.
/// </summary>
public static class WebAudio
{
    /// <summary>The browser's render quantum: parameters of k-rate are read once a block.</summary>
    public const int Block = 128;
}

/// <summary>
/// An AudioParam driven only by `setTargetAtTime` (the web game's `setTo`): from wherever it is,
/// towards `target`, by e^(-t/tau). The value can be read once a block (k-rate) or stepped each
/// sample (a-rate, `Next`).
/// </summary>
public sealed class Param
{
    public double Value;
    double _target, _k = 1, _tau;
    readonly double _min, _max;
    public Param(double value, double min = double.NegativeInfinity, double max = double.PositiveInfinity) { Value = _target = value; _min = min; _max = max; }

    /// <summary>`param.setTargetAtTime(value, now, tau)`, given at the start of the block being rendered (now).</summary>
    public void SetTarget(double target, double tau, double sampleRate)
    {
        _target = target;
        _tau = tau;
        _k = tau <= 0 ? 0 : Math.Exp(-1 / (tau * sampleRate));
    }

    /// <summary>`param.value = v` (no automation).</summary>
    public void Set(double v) { Value = _target = v; _k = 1; }

    public double Target => _target;
    /// <summary>Settled on its target (within a millionth): nothing left to step.</summary>
    public bool Settled => Value == _target;

    /// <summary>The value to use for this sample (clamped to the parameter's range), then one sample on.</summary>
    public double Next()
    {
        double v = Value;
        if (v != _target)
        {
            Value = _target + (v - _target) * _k;
            if (Math.Abs(Value - _target) < 1e-7 * Math.Max(1, Math.Abs(_target))) Value = _target;
        }
        return v < _min ? _min : v > _max ? _max : v;
    }

    /// <summary>The value at the start of this block (k-rate, clamped), then a whole block on.</summary>
    public double NextBlock()
    {
        double v = Value;
        if (v != _target)
        {
            Value = _target + (v - _target) * Math.Pow(_k, WebAudio.Block);
            if (Math.Abs(Value - _target) < 1e-7 * Math.Max(1, Math.Abs(_target))) Value = _target;
        }
        return v < _min ? _min : v > _max ? _max : v;
    }
}

/// <summary>
/// A BiquadFilterNode: the specification's formulas (the Audio EQ Cookbook's, with the Web
/// Audio quirk that a low pass's and high pass's Q is in decibels). Its frequency is a parameter
/// driven by `setTargetAtTime`; the coefficients are worked out once a block (the browser does
/// it each sample while the frequency moves: at the time constants used here, 30 ms and more,
/// the two differ by less than a block's change of a few hundredths of a per cent).
/// </summary>
public sealed class Biquad
{
    public enum Kind { Lowpass, Highpass, Bandpass, Lowshelf }
    readonly Kind _kind;
    readonly double _sr;
    public readonly Param Frequency;
    public double Q, Gain;
    double b0, b1, b2, a1, a2, x1, x2, y1, y2;
    double _f = -1, _q = double.NaN, _g = double.NaN;

    public Biquad(Kind kind, double frequency, double q, double sampleRate, double gainDb = 0)
    {
        _kind = kind;
        _sr = sampleRate;
        Frequency = new Param(frequency, 0, sampleRate / 2);
        Q = q;
        Gain = gainDb;
    }

    void Coefficients(double f)
    {
        if (f == _f && Q == _q && Gain == _g) return;
        _f = f; _q = Q; _g = Gain;
        double nyq = _sr / 2;
        double fn = Math.Clamp(f / nyq, 0, 1);
        double w0 = Math.PI * fn, c = Math.Cos(w0), s = Math.Sin(w0);
        double B0, B1, B2, A0, A1, A2;
        switch (_kind)
        {
            case Kind.Lowpass:
            {
                double alpha = s / (2 * Math.Pow(10, Q / 20));
                B0 = (1 - c) / 2; B1 = 1 - c; B2 = (1 - c) / 2; A0 = 1 + alpha; A1 = -2 * c; A2 = 1 - alpha;
                break;
            }
            case Kind.Highpass:
            {
                double alpha = s / (2 * Math.Pow(10, Q / 20));
                B0 = (1 + c) / 2; B1 = -(1 + c); B2 = (1 + c) / 2; A0 = 1 + alpha; A1 = -2 * c; A2 = 1 - alpha;
                break;
            }
            case Kind.Bandpass:
            {
                double alpha = s / (2 * Q);
                B0 = alpha; B1 = 0; B2 = -alpha; A0 = 1 + alpha; A1 = -2 * c; A2 = 1 - alpha;
                break;
            }
            default: // lowshelf, S = 1
            {
                double A = Math.Pow(10, Gain / 40);
                double alpha = s / 2 * Math.Sqrt((A + 1 / A) * (1 / 1.0 - 1) + 2);
                double k = 2 * Math.Sqrt(A) * alpha;
                B0 = A * ((A + 1) - (A - 1) * c + k);
                B1 = 2 * A * ((A - 1) - (A + 1) * c);
                B2 = A * ((A + 1) - (A - 1) * c - k);
                A0 = (A + 1) + (A - 1) * c + k;
                A1 = -2 * ((A - 1) + (A + 1) * c);
                A2 = (A + 1) + (A - 1) * c - k;
                break;
            }
        }
        b0 = B0 / A0; b1 = B1 / A0; b2 = B2 / A0; a1 = A1 / A0; a2 = A2 / A0;
    }

    /// <summary>Filters one block in place.</summary>
    public void Process(float[] buf, int n)
    {
        Coefficients(Frequency.NextBlock());
        double X1 = x1, X2 = x2, Y1 = y1, Y2 = y2;
        for (int i = 0; i < n; i++)
        {
            double x = buf[i];
            double y = b0 * x + b1 * X1 + b2 * X2 - a1 * Y1 - a2 * Y2;
            X2 = X1; X1 = x; Y2 = Y1; Y1 = y;
            buf[i] = (float)y;
        }
        // (Denormals: a filter left ringing down to nothing would slow the thread.)
        if (Math.Abs(Y1) < 1e-25 && Math.Abs(Y2) < 1e-25) { Y1 = Y2 = 0; }
        x1 = X1; x2 = X2; y1 = Y1; y2 = Y2;
    }
}

/// <summary>Mono samples and their rate (the browser's AudioBuffer, decoded at the context's rate).</summary>
public sealed class Recording
{
    public readonly float[] Data;
    public readonly double Rate;
    public Recording(float[] data, double rate) { Data = data; Rate = rate; }

    /// <summary>16-bit little-endian mono PCM, as written by tools/audio/decode.cjs.</summary>
    public static Recording FromPcm16(byte[] bytes, double rate)
    {
        var d = new float[bytes.Length / 2];
        for (int i = 0; i < d.Length; i++) d[i] = (short)(bytes[2 * i] | (bytes[2 * i + 1] << 8)) / 32767f;
        return new Recording(d, rate);
    }
}

/// <summary>
/// An AudioBufferSourceNode, looped or once, read as Chromium reads one: a read place in frames
/// stepped by playbackRate x (the buffer's rate / the context's), linear between samples, wrapped
/// by the loop's length once past its end. playbackRate is k-rate.
/// </summary>
public sealed class BufferSource
{
    readonly Recording _rec;
    readonly double _ratio;
    readonly bool _loop;
    readonly double _start, _end;
    double _at;
    public readonly Param PlaybackRate;
    public bool Ended { get; private set; }

    public BufferSource(Recording rec, double contextRate, bool loop, double loopStart, double loopEnd, double offset, double rate = 1)
    {
        _rec = rec;
        _ratio = rec.Rate / contextRate;
        _loop = loop;
        _start = loopStart * rec.Rate;
        _end = loop ? loopEnd * rec.Rate : rec.Data.Length;
        _at = offset * rec.Rate;
        PlaybackRate = new Param(rate);
    }

    /// <summary>Moves on one block unheard (a gated layer: the time goes on, nothing is made).</summary>
    public void Skip(int n)
    {
        if (Ended) return;
        _at += PlaybackRate.NextBlock() * _ratio * n;
        if (_loop) { while (_at >= _end) _at -= _end - _start; }
        else if (_at >= _rec.Data.Length) Ended = true;
    }

    /// <summary>Writes one block (silence once a one-shot has run out).</summary>
    public void Render(float[] out_, int n)
    {
        if (Ended) { Array.Clear(out_, 0, n); return; }
        double step = PlaybackRate.NextBlock() * _ratio;
        var d = _rec.Data;
        int len = d.Length;
        for (int i = 0; i < n; i++)
        {
            int k = (int)_at;
            double f = _at - k;
            // (Past the buffer's end the next sample wraps to the loop, as Chromium's; inside it, the pad after a
            // loop's end holds the loop's start again, so a sample past loopEnd is the right one.)
            int k2 = k + 1;
            if (k2 >= len) k2 = _loop ? (int)(_at + 1 - (_end - _start)) : k;
            float s1 = k < len ? d[k] : 0, s2 = k2 < len ? d[k2] : 0;
            out_[i] = (float)(s1 + f * (s2 - s1));
            _at += step;
            if (_loop)
            {
                if (_at >= _end) _at -= _end - _start;
            }
            else if (_at >= len)
            {
                Ended = true;
                for (int j = i + 1; j < n; j++) out_[j] = 0;
                return;
            }
        }
    }
}

/// <summary>
/// The PannerNode as the game makes them (equal power, inverse distance, rolloff 1): her sound
/// placed in the world against the listener's ears. Worked out once a block from where both are.
/// </summary>
public sealed class Panner
{
    readonly double _ref, _max;
    public readonly Param X = new(0), Y = new(0), Z = new(0);
    public Panner(double refDistance, double maxDistance) { _ref = refDistance; _max = maxDistance; }

    /// <summary>Left and right gains for a mono source this block (distance and pan together).</summary>
    public (double l, double r) Gains(Listener ls)
    {
        double sx = X.NextBlock(), sy = Y.NextBlock(), sz = Z.NextBlock();
        double lx = ls.X.Value, ly = ls.Y.Value, lz = ls.Z.Value;
        double dx = sx - lx, dy = sy - ly, dz = sz - lz;
        double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
        // Inverse distance.
        double d = Math.Clamp(dist, _ref, _max);
        double gain = _ref / (_ref + 1 * (d - _ref));
        // Azimuth (the specification's algorithm).
        double azimuth = 0;
        if (dist > 0)
        {
            dx /= dist; dy /= dist; dz /= dist;
            double fx = ls.FX.Value, fy = ls.FY.Value, fz = ls.FZ.Value;
            double ux = ls.UX.Value, uy = ls.UY.Value, uz = ls.UZ.Value;
            // right = forward x up
            double rx = fy * uz - fz * uy, ry = fz * ux - fx * uz, rz = fx * uy - fy * ux;
            double rl = Math.Sqrt(rx * rx + ry * ry + rz * rz);
            double fl = Math.Sqrt(fx * fx + fy * fy + fz * fz);
            if (rl > 0 && fl > 0)
            {
                rx /= rl; ry /= rl; rz /= rl;
                fx /= fl; fy /= fl; fz /= fl;
                // up = right x forward
                double px = ry * fz - rz * fy, py = rz * fx - rx * fz, pz = rx * fy - ry * fx;
                double up = dx * px + dy * py + dz * pz;
                double qx = dx - up * px, qy = dy - up * py, qz = dz - up * pz;
                double ql = Math.Sqrt(qx * qx + qy * qy + qz * qz);
                if (ql > 0)
                {
                    qx /= ql; qy /= ql; qz /= ql;
                    azimuth = 180 * Math.Acos(Math.Clamp(qx * rx + qy * ry + qz * rz, -1, 1)) / Math.PI;
                    if (qx * fx + qy * fy + qz * fz < 0) azimuth = 360 - azimuth;
                    azimuth = azimuth <= 90 ? 90 - azimuth : 450 - azimuth;
                }
            }
        }
        // Equal power, a mono source.
        azimuth = Math.Clamp(azimuth, -180, 180);
        if (azimuth < -90) azimuth = -180 - azimuth;
        else if (azimuth > 90) azimuth = 180 - azimuth;
        double x = (azimuth + 90) / 180;
        return (gain * Math.Cos(x * Math.PI / 2), gain * Math.Sin(x * Math.PI / 2));
    }
}

/// <summary>The AudioListener: where the ears are and which way they face.</summary>
public sealed class Listener
{
    public readonly Param X = new(0), Y = new(0), Z = new(0), FX = new(0), FY = new(0), FZ = new(-1), UX = new(0), UY = new(1), UZ = new(0);
    public void Step()
    {
        X.NextBlock(); Y.NextBlock(); Z.NextBlock(); FX.NextBlock(); FY.NextBlock(); FZ.NextBlock(); UX.NextBlock(); UY.NextBlock(); UZ.NextBlock();
    }
}
