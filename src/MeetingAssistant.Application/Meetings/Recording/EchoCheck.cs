using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;

namespace MeetingAssistant.Application.Meetings.Recording;

/// <summary>
/// Эхо ли фраза «Я»: собеседник, которого слышит микрофон, а не своя речь.
/// </summary>
public interface IEchoCheck
{
    /// <param name="phrase">Звук фразы «Я».</param>
    /// <param name="others">
    /// Звук «Собеседников» от начала фразы минус <see cref="EchoCheck.MaxDelay"/> до её конца плюс
    /// <see cref="EchoCheck.MaxLead"/>; звука нет - тишина.
    /// </param>
    bool IsEcho(ReadOnlySpan<float> phrase, ReadOnlySpan<float> others);
}

/// <summary>
/// Эхо - фраза «Я», чей звук повторяет звук «Собеседников»: наибольшая по модулю нормированная взаимная корреляция
/// при сдвиге «Я» от <see cref="MaxLead"/> раньше до <see cref="MaxDelay"/> позже «Собеседников» не ниже
/// <see cref="Threshold"/>.
/// </summary>
/// <remarks>
/// Пороги - константы: их меняет замер, а не машина (<c>docs/measurements.md</c>, «Эхо в канале «Я»»; расчёт тот же,
/// что в <c>prototype/echo_check.py</c>, на нём сняты числа). Окно несимметричное: эхо приходит в «Я» после звука
/// собеседника, а свой голос, вернувшийся в «Собеседниках», - раньше, и такая фраза своя.
/// </remarks>
internal sealed class EchoCheck : IEchoCheck
{
    public const float Threshold = 0.5f;

    /// <summary>
    /// Оба канала усредняются по стольку отсчётов: разделение эха и своей речи то же, счёт в 16 раз дешевле.
    /// </summary>
    public const int Decimation = 4;

    /// <summary>
    /// Насколько «Я» может отставать от «Собеседников»: путь звука через гарнитуру или динамики.
    /// </summary>
    public static readonly TimeSpan MaxDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Насколько «Я» может опережать «Собеседников»: запас на смещение каналов.
    /// </summary>
    public static readonly TimeSpan MaxLead = TimeSpan.FromMilliseconds(50);

    public bool IsEcho(ReadOnlySpan<float> phrase, ReadOnlySpan<float> others)
    {
        int phraseLength = phrase.Length / Decimation;
        int othersLength = others.Length / Decimation;
        int shifts = othersLength - phraseLength + 1;

        if (phraseLength == 0 || shifts <= 0)
        {
            return false;
        }

        float[] me = ArrayPool<float>.Shared.Rent(phraseLength);
        float[] them = ArrayPool<float>.Shared.Rent(othersLength);
        double[] energies = ArrayPool<double>.Shared.Rent(othersLength + 1);

        try
        {
            Span<float> meSpan = me.AsSpan(0, phraseLength);
            Span<float> themSpan = them.AsSpan(0, othersLength);
            Span<double> cumulative = energies.AsSpan(0, othersLength + 1);
            double meEnergy = Centered(phrase, meSpan);
            _ = Centered(others, themSpan);

            if (meEnergy <= 0)
            {
                return false;
            }

            cumulative[0] = 0;

            for (int index = 0; index < othersLength; index++)
            {
                cumulative[index + 1] = cumulative[index] + ((double)themSpan[index] * themSpan[index]);
            }

            for (int shift = 0; shift < shifts; shift++)
            {
                double energy = cumulative[shift + phraseLength] - cumulative[shift];

                if (energy <= 0)
                {
                    continue;
                }

                double correlation = Math.Abs(Dot(themSpan.Slice(shift, phraseLength), meSpan)) / Math.Sqrt(energy * meEnergy);

                if (correlation >= Threshold)
                {
                    return true;
                }
            }

            return false;
        }
        finally
        {
            ArrayPool<float>.Shared.Return(me);
            ArrayPool<float>.Shared.Return(them);
            ArrayPool<double>.Shared.Return(energies);
        }
    }

    /// <summary>
    /// Звук, усреднённый по <see cref="Decimation"/> отсчётов, без своего среднего.
    /// </summary>
    /// <returns>Энергия результата.</returns>
    private static double Centered(ReadOnlySpan<float> source, Span<float> target)
    {
        double sum = 0;

        for (int index = 0; index < target.Length; index++)
        {
            float total = 0;

            foreach (float sample in source.Slice(index * Decimation, Decimation))
            {
                total += sample;
            }

            target[index] = total / Decimation;
            sum += target[index];
        }

        float mean = (float)(sum / target.Length);
        double energy = 0;

        for (int index = 0; index < target.Length; index++)
        {
            target[index] -= mean;
            energy += (double)target[index] * target[index];
        }

        return energy;
    }

    private static double Dot(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        ReadOnlySpan<Vector<float>> leftVectors = MemoryMarshal.Cast<float, Vector<float>>(left);
        ReadOnlySpan<Vector<float>> rightVectors = MemoryMarshal.Cast<float, Vector<float>>(right);
        Vector<float> accumulated = Vector<float>.Zero;

        for (int index = 0; index < leftVectors.Length; index++)
        {
            accumulated += leftVectors[index] * rightVectors[index];
        }

        double result = Vector.Sum(accumulated);

        for (int index = leftVectors.Length * Vector<float>.Count; index < left.Length; index++)
        {
            result += (double)left[index] * right[index];
        }

        return result;
    }
}
