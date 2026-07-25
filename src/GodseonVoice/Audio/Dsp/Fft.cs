namespace GodseonVoice.Audio.Dsp;

/// <summary>제자리 radix-2 복소 FFT. 크기는 2의 제곱수여야 한다.</summary>
public static class Fft
{
    /// <param name="sign">+1 = 정변환, -1 = 역변환(스케일 없음).</param>
    public static void Transform(double[] re, double[] im, int n, int sign)
    {
        // 비트 반전 정렬
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (var len = 2; len <= n; len <<= 1)
        {
            var ang = sign * 2 * Math.PI / len;
            var wRe = Math.Cos(ang);
            var wIm = Math.Sin(ang);
            for (var i = 0; i < n; i += len)
            {
                double curRe = 1, curIm = 0;
                var half = len >> 1;
                for (var k = 0; k < half; k++)
                {
                    var uRe = re[i + k];
                    var uIm = im[i + k];
                    var vRe = re[i + k + half] * curRe - im[i + k + half] * curIm;
                    var vIm = re[i + k + half] * curIm + im[i + k + half] * curRe;

                    re[i + k] = uRe + vRe;
                    im[i + k] = uIm + vIm;
                    re[i + k + half] = uRe - vRe;
                    im[i + k + half] = uIm - vIm;

                    var nextRe = curRe * wRe - curIm * wIm;
                    curIm = curRe * wIm + curIm * wRe;
                    curRe = nextRe;
                }
            }
        }
    }
}
