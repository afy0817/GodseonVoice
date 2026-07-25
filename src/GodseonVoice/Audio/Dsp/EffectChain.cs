using NAudio.Wave;

namespace GodseonVoice.Audio.Dsp;

/// <summary>체인이 어디에 붙는지. 붙는 위치에 따라 들어가는 단계가 다르다.</summary>
public enum EffectChainRole
{
    /// <summary>소스(마이크 · 앱) 하나에 붙는 체인 — 리미터를 뺀 모든 단계.</summary>
    Source,

    /// <summary>모든 소스를 합친 최종 믹스에 붙는 체인 — 리미터만.</summary>
    Master,
}

/// <summary>
/// 이펙트 체인. ISampleProvider 데코레이터를 순서대로 감싼 것이 곧 처리 순서다.
///
/// 게이트 → EQ → 컴프레서 → 보이스 엔진(피치·포먼트 + 오토튠) → 음색 가공(그릿·서브·재미)
///        → 에코 · 리버브   ‖ (여기까지 소스별)   합산 후 →   리미터
/// (설계 메모 §3 의 권장 순서. 오토튠은 지연을 아끼려고 피치 단계에 합쳐져 있다.
///  리미터만 마스터로 뺀 이유는 소스를 다 합친 뒤에 클리핑을 막아야 의미가 있기 때문이다.)
/// </summary>
public sealed class EffectChain
{
    private readonly DspSettingsHolder _holder = new();
    private readonly EffectProvider[] _stages;

    public EffectChain(ISampleProvider source, EffectChainRole role = EffectChainRole.Source)
    {
        Role = role;

        if (role == EffectChainRole.Master)
        {
            var master = new LimiterEffect(source, _holder);
            _stages = [master];
            Output = master;
            return;
        }

        var gate = new NoiseGateEffect(source, _holder);
        var eq = new EqualizerEffect(gate, _holder);
        var comp = new CompressorEffect(eq, _holder);
        var pitch = new PitchStageEffect(comp, _holder);
        var character = new CharacterEffect(pitch, _holder);
        var echo = new EchoReverbEffect(character, _holder);

        _stages = [gate, eq, comp, pitch, character, echo];
        Output = echo;
    }

    public EffectChainRole Role { get; }

    /// <summary>체인의 마지막 단계 = 최종 출력.</summary>
    public ISampleProvider Output { get; }

    public DspSettings Settings => _holder.Current;

    public void Update(DspSettings settings) => _holder.Set(settings);

    /// <summary>현재 켜져 있는 단계들이 더하는 지연(ms).</summary>
    public double LatencyMs
    {
        get
        {
            var s = _holder.Current;
            if (!s.EffectsOn) return 0;

            double total = 0;
            foreach (var stage in _stages)
            {
                switch (stage)
                {
                    case PitchStageEffect p when s.Pitch.Enabled: total += p.LatencyMs; break;
                    case LimiterEffect l when s.Limiter.Enabled: total += l.LatencyMs; break;
                }
            }
            return total;
        }
    }
}
