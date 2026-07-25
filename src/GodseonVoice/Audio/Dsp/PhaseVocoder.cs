// ─────────────────────────────────────────────────────────────────────────────
//  이 파일의 STFT 분석 · 합성 부분은 smbPitchShift.cpp 를 C# 으로 이식한 것이다.
//  아래 저작권 표시와 라이선스는 WOL 의 요구에 따라 그대로 싣는다.
//
//  COPYRIGHT 1999-2009 Stephan M. Bernsee <smb [AT] dspdimension [DOT] com>
//
//                        The Wide Open License (WOL)
//
//  Permission to use, copy, modify, distribute and sell this software and its
//  documentation for any purpose is hereby granted without fee, provided that
//  the above copyright notice and this license appear in all source copies.
//  THIS SOFTWARE IS PROVIDED "AS IS" WITHOUT EXPRESS OR IMPLIED WARRANTY OF
//  ANY KIND. See http://www.dspguru.com/wol.htm for more information.
//
//  켑스트럼 리프터링으로 포먼트를 분리하는 단계(pitchRatio ≠ formantRatio 경로)는
//  원본에 없는 이 프로젝트의 추가 구현이다.
// ─────────────────────────────────────────────────────────────────────────────

namespace GodseonVoice.Audio.Dsp;

/// <summary>
/// 위상 보코더 기반 피치 · 포먼트 시프터 (채널당 1개, 상태 있음).
///
/// STFT 골격은 smbPitchShift(Bernsee) 를 이식했다 — 위 라이선스 고지 참조.
///   1) STFT 로 빈마다 크기와 "실제 주파수"를 구한다.
///   2) 켑스트럼 리프터링으로 스펙트럼 포락(= 포먼트)을 분리해 나눠 준다.
///   3) 남은 여진(excitation)만 pitchRatio 로 이동시킨다  → 피치만 변한다.
///   4) 포락을 formantRatio 로 주파수축 워핑해 다시 곱한다 → 포먼트만 변한다.
/// 덕분에 피치와 포먼트를 서로 독립적으로 조절할 수 있다("피치만 바꾸면 다람쥐 소리" 방지).
///
/// pitchRatio == formantRatio 인 경우(포락을 유지할 필요가 없을 때)는 포락 계산을 건너뛴다.
/// </summary>
public sealed class PhaseVocoder
{
    public const int FftSize = 2048;
    private const int Osamp = 4;
    private const int StepSize = FftSize / Osamp;
    private const int Bins = FftSize / 2;
    private const int InFifoLatency = FftSize - StepSize;

    /// <summary>켑스트럼 리프터 차단 지점. 이보다 큰 quefrency(=하모닉 성분)는 버린다.</summary>
    private const int LifterCutoff = 110;

    /// <summary>
    /// OLA 합성 보정. hop = FftSize/Osamp 로 겹쳐 더할 때 분석·합성 양쪽에 Hann 창이 곱해지므로
    /// 겹친 구간의 이득이 Σw²(75% 오버랩 Hann 이면 1.5)가 되어 그대로 두면 +3.5 dB 커진다.
    /// 원본 smbPitchShift 에는 이 나눗셈이 없어서 통과만 해도 소리가 커졌다.
    /// Σw² = 0.375 · Osamp (Hann 창의 성질).
    /// </summary>
    private const double OlaGain = 0.375 * Osamp;

    private readonly double[] _window = new double[FftSize];
    private readonly float[] _inFifo = new float[FftSize];
    private readonly float[] _outFifo = new float[FftSize];
    private readonly double[] _outAccum = new double[FftSize * 2];

    private readonly double[] _lastPhase = new double[Bins + 1];
    private readonly double[] _sumPhase = new double[Bins + 1];

    private readonly double[] _re = new double[FftSize];
    private readonly double[] _im = new double[FftSize];

    private readonly double[] _anaMag = new double[Bins + 1];
    private readonly double[] _anaFreq = new double[Bins + 1];
    private readonly double[] _synMag = new double[Bins + 1];
    private readonly double[] _synFreq = new double[Bins + 1];

    private readonly double[] _env = new double[Bins + 1];
    private readonly double[] _cepRe = new double[FftSize];
    private readonly double[] _cepIm = new double[FftSize];

    private int _rover = InFifoLatency;

    /// <summary>이 처리기가 더하는 지연(샘플).</summary>
    public static int LatencySamples => FftSize;

    public PhaseVocoder()
    {
        for (var i = 0; i < FftSize; i++)
            _window[i] = -0.5 * Math.Cos(2 * Math.PI * i / FftSize) + 0.5; // Hann
    }

    public void Reset()
    {
        Array.Clear(_inFifo);
        Array.Clear(_outFifo);
        Array.Clear(_outAccum);
        Array.Clear(_lastPhase);
        Array.Clear(_sumPhase);
        _rover = InFifoLatency;
    }

    /// <summary>
    /// 인터리브 버퍼에서 <paramref name="channel"/> 채널만 골라 제자리 처리한다.
    /// </summary>
    public void Process(float[] buffer, int offset, int frames, int channels, int channel,
                        double pitchRatio, double formantRatio, int sampleRate)
    {
        var freqPerBin = (double)sampleRate / FftSize;
        var expct = 2 * Math.PI * StepSize / FftSize;
        var separateEnvelope = Math.Abs(pitchRatio - formantRatio) > 1e-4;

        for (var f = 0; f < frames; f++)
        {
            var idx = offset + f * channels + channel;

            _inFifo[_rover] = buffer[idx];
            buffer[idx] = _outFifo[_rover - InFifoLatency];
            _rover++;

            if (_rover < FftSize) continue;
            _rover = InFifoLatency;

            // ── 분석 ────────────────────────────────────────────────
            for (var k = 0; k < FftSize; k++)
            {
                _re[k] = _inFifo[k] * _window[k];
                _im[k] = 0;
            }
            Fft.Transform(_re, _im, FftSize, -1);

            for (var k = 0; k <= Bins; k++)
            {
                var real = _re[k];
                var imag = _im[k];
                var magn = 2 * Math.Sqrt(real * real + imag * imag);
                var phase = Math.Atan2(imag, real);

                var delta = phase - _lastPhase[k];
                _lastPhase[k] = phase;

                delta -= k * expct;
                var qpd = (int)(delta / Math.PI);
                if (qpd >= 0) qpd += qpd & 1;
                else qpd -= qpd & 1;
                delta -= Math.PI * qpd;

                delta = Osamp * delta / (2 * Math.PI);

                _anaMag[k] = magn;
                _anaFreq[k] = k * freqPerBin + delta * freqPerBin;
            }

            // ── 포락 분리 ───────────────────────────────────────────
            if (separateEnvelope)
            {
                ComputeEnvelope();
                for (var k = 0; k <= Bins; k++)
                    _anaMag[k] /= Math.Max(_env[k], 1e-9);
            }

            // ── 피치 이동 ───────────────────────────────────────────
            Array.Clear(_synMag);
            Array.Clear(_synFreq);
            for (var k = 0; k <= Bins; k++)
            {
                var target = (int)(k * pitchRatio);
                if (target < 0 || target > Bins) continue;
                _synMag[target] += _anaMag[k];
                _synFreq[target] = _anaFreq[k] * pitchRatio;
            }

            // ── 포먼트 워핑 후 포락 복원 ────────────────────────────
            if (separateEnvelope)
            {
                for (var k = 0; k <= Bins; k++)
                {
                    var src = k / formantRatio;
                    var i0 = (int)src;
                    double envValue;
                    if (i0 >= Bins) envValue = _env[Bins];
                    else
                    {
                        var t = src - i0;
                        envValue = _env[i0] * (1 - t) + _env[i0 + 1] * t;
                    }
                    _synMag[k] *= envValue;
                }
            }

            // ── 합성 ────────────────────────────────────────────────
            for (var k = 0; k <= Bins; k++)
            {
                var magn = _synMag[k];
                var tmp = _synFreq[k];

                tmp -= k * freqPerBin;
                tmp /= freqPerBin;
                tmp = 2 * Math.PI * tmp / Osamp;
                tmp += k * expct;

                _sumPhase[k] += tmp;
                var phase = _sumPhase[k];

                _re[k] = magn * Math.Cos(phase);
                _im[k] = magn * Math.Sin(phase);
            }
            for (var k = Bins + 1; k < FftSize; k++)
            {
                _re[k] = 0;
                _im[k] = 0;
            }

            Fft.Transform(_re, _im, FftSize, 1);

            for (var k = 0; k < FftSize; k++)
                _outAccum[k] += 2 * _window[k] * _re[k] / (Bins * Osamp * OlaGain);

            for (var k = 0; k < StepSize; k++)
                _outFifo[k] = (float)_outAccum[k];

            Array.Copy(_outAccum, StepSize, _outAccum, 0, FftSize);
            Array.Clear(_outAccum, FftSize, StepSize);

            for (var k = 0; k < InFifoLatency; k++)
                _inFifo[k] = _inFifo[k + StepSize];
        }
    }

    /// <summary>켑스트럼 리프터링으로 스펙트럼 포락을 구한다(결과는 <see cref="_env"/>).</summary>
    private void ComputeEnvelope()
    {
        // 대칭 실수열로 만들어 FFT → 실수 켑스트럼
        for (var k = 0; k <= Bins; k++)
        {
            var v = Math.Log(Math.Max(_anaMag[k], 1e-7));
            _cepRe[k] = v;
            if (k > 0 && k < Bins) _cepRe[FftSize - k] = v;
            _cepIm[k] = 0;
            if (k > 0 && k < Bins) _cepIm[FftSize - k] = 0;
        }
        Fft.Transform(_cepRe, _cepIm, FftSize, -1);

        // 리프터: 낮은 quefrency 만 남긴다(= 매끄러운 포락)
        for (var q = LifterCutoff; q <= FftSize - LifterCutoff; q++)
        {
            _cepRe[q] = 0;
            _cepIm[q] = 0;
        }

        Fft.Transform(_cepRe, _cepIm, FftSize, 1);

        for (var k = 0; k <= Bins; k++)
            _env[k] = Math.Exp(_cepRe[k] / FftSize);
    }
}
