"""Сверка звука фраз «Я» со звуком «Собеседников»: эхо собеседника в микрофоне или своя речь (#97).

Запуск: python echo_check.py [--lag ОТ ДО] [--decimate N] [--threshold T] <корень репозитория> <каталог встречи>...
В каталоге встречи - audio.wav стерео (L - «Я», R - «Собеседники») и, если есть, transcript.md.

Фразы «Я» режет Silero VAD с параметрами продукта. Для каждой фразы - наибольшая по модулю нормированная взаимная
корреляция с «Собеседниками» на том же отрезке при сдвиге «Я» относительно «Собеседников» от ОТ до ДО мс (плюс -
«Я» позже; по умолчанию от -50 до +300). Перед сверкой оба канала прореживаются в N раз средним по N отсчётам
(по умолчанию 4).

Печатает строку на фразу: встреча, начало, длительность, корреляция, сдвиг в мс, пики каналов, есть ли у фразы
строка «Я» в транскрипте и похожесть её текста на строки «Собеседников» рядом; затем по встрече - сколько фраз не
ниже порога и наибольшая корреляция среди фраз ниже него. Текст транскрипта не печатается.
"""
import argparse
import os
import re
import wave
from difflib import SequenceMatcher

import numpy as np
import sherpa_onnx

LINE = re.compile(r"^\d+\t[\d.]+\t\[(\d\d):(\d\d):(\d\d)\] (Я|Собеседники): ?(.*)$")

# Строка «Я» фразы - начатая не дальше этого от начала фразы; строки «Собеседников» для сверки текста - начатые
# не раньше OTHERS_BEFORE до начала фразы и не позже OTHERS_AFTER после него.
OWN_TOLERANCE = 1.5
OTHERS_BEFORE = 10
OTHERS_AFTER = 5


def transcript(path):
    """Строки транскрипта: начало в секундах, канал, слова строчными."""
    if not os.path.exists(path):
        return []
    lines = []
    for raw in open(path, encoding="utf-8"):
        m = LINE.match(raw.rstrip("\n"))
        if m:
            h, mi, s, channel, text = m.groups()
            words = " ".join(re.findall(r"\w+", text.lower().replace("ё", "е")))
            lines.append((int(h) * 3600 + int(mi) * 60 + int(s), channel, words))
    return lines


def text_similarity(lines, t0):
    """Строка «Я» у фразы и наибольшая похожесть её текста на строки «Собеседников» рядом (difflib, 0-1)."""
    own = [x for (t, ch, x) in lines if ch == "Я" and abs(t - t0) <= OWN_TOLERANCE]
    near = [x for (t, ch, x) in lines if ch == "Собеседники" and t0 - OTHERS_BEFORE <= t <= t0 + OTHERS_AFTER]
    best = max((SequenceMatcher(None, a, b).ratio() for a in own for b in near if a and b), default=0.0)
    return bool(own), best


def phrases(root, signal, sr):
    """Фразы канала как в продукте: Silero VAD, порог 0.5, пауза 0.5 с, речь от 0.25 с, порог длины 20 с."""
    cfg = sherpa_onnx.VadModelConfig()
    cfg.sample_rate = sr
    cfg.silero_vad.model = os.path.join(root, "models", "silero_vad.onnx")
    cfg.silero_vad.threshold = 0.5
    cfg.silero_vad.min_silence_duration = 0.5
    cfg.silero_vad.min_speech_duration = 0.25
    cfg.silero_vad.max_speech_duration = 20
    vad = sherpa_onnx.VoiceActivityDetector(cfg, buffer_size_in_seconds=120)
    ws = cfg.silero_vad.window_size
    found = []
    for i in range(0, len(signal) - ws, ws):
        vad.accept_waveform(signal[i:i + ws])
        while not vad.empty():
            found.append((vad.front.start, len(vad.front.samples)))
            vad.pop()
    vad.flush()
    while not vad.empty():
        found.append((vad.front.start, len(vad.front.samples)))
        vad.pop()
    return found


def decimate(x, n):
    size = len(x) // n * n
    return x[:size].reshape(-1, n).mean(axis=1)


def correlation(me, others, start, length, lag_from, lag_to, n):
    """Наибольшая нормированная корреляция фразы «Я» с «Собеседниками» и её сдвиг в отсчётах исходной частоты.

    Сдвиг d - «Я» позже «Собеседников» на d: с фразой сравнивается others[start - d : start - d + length].
    Отрезок «Собеседников» за краем записи - тишина.
    """
    lo = start - lag_to
    hi = start - lag_from + length
    window = np.zeros(hi - lo, dtype=np.float32)
    a, b = max(lo, 0), min(hi, len(others))
    if b > a:
        window[a - lo:b - lo] = others[a:b]
    m = decimate(me[start:start + length], n).astype(np.float64)
    o = decimate(window, n).astype(np.float64)
    m -= m.mean()
    o -= o.mean()
    count = len(o) - len(m) + 1
    if len(m) == 0 or count <= 0:
        return 0.0, 0
    size = 1 << int(np.ceil(np.log2(len(o) + len(m))))
    c = np.fft.irfft(np.fft.rfft(o, size) * np.conj(np.fft.rfft(m, size)), size)[:count]
    cs = np.concatenate([[0.0], np.cumsum(o * o)])
    energy = cs[len(m):] - cs[:-len(m)]
    value = c / (np.sqrt(np.maximum(energy, 0.0) * float((m * m).sum())) + 1e-12)
    # По модулю: тракт устройства может перевернуть полярность эха.
    k = int(np.argmax(np.abs(value)))
    # Индекс k - начало окна «Собеседников» lo + k*n, то есть сдвиг start - (lo + k*n).
    return float(abs(value[k])), start - (lo + k * n)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--lag", nargs=2, type=float, default=[-50, 300], metavar=("ОТ", "ДО"))
    parser.add_argument("--decimate", type=int, default=4)
    parser.add_argument("--threshold", type=float, default=0.5)
    parser.add_argument("root")
    parser.add_argument("meetings", nargs="+")
    args = parser.parse_args()

    for meeting in args.meetings:
        name = os.path.basename(meeting.rstrip("/"))
        w = wave.open(os.path.join(meeting, "audio.wav"))
        sr = w.getframerate()
        audio = np.frombuffer(w.readframes(w.getnframes()), dtype=np.int16).reshape(-1, 2).astype(np.float32) / 32768
        me, others = audio[:, 0].copy(), audio[:, 1].copy()
        lines = transcript(os.path.join(meeting, "transcript.md"))
        lag_from = int(round(args.lag[0] / 1000 * sr))
        lag_to = int(round(args.lag[1] / 1000 * sr))
        above, below_max, total = 0, 0.0, 0
        for start, length in phrases(args.root, me, sr):
            value, lag = correlation(me, others, start, length, lag_from, lag_to, args.decimate)
            t0 = start / sr
            end = min(start + length, len(others))
            peak_others = float(np.abs(others[start:end]).max()) * 32768 if end > start else 0.0
            has_line, similarity = text_similarity(lines, t0)
            peak_me = float(np.abs(me[start:start + length]).max()) * 32768
            print(f"{name}\t{int(t0 // 60):02d}:{t0 % 60:04.1f}\t{length / sr:.1f}\t{value:.2f}\t"
                  f"{lag / sr * 1000:+.0f}\t{peak_me:.0f}\t{peak_others:.0f}\t"
                  f"{'строка' if has_line else '-'}\t{similarity:.2f}")
            total += 1
            if value >= args.threshold:
                above += 1
            else:
                below_max = max(below_max, value)
        print(f"# {name}: фраз {total}, не ниже {args.threshold}: {above}, наибольшая ниже порога {below_max:.2f}")


if __name__ == "__main__":
    main()
