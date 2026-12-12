"""Правило вопроса без «?» на транскриптах `meeting replay` (`docs/measurements.md`, «Вопрос без «?»»).

Повод по новому правилу: предложение фразы начинается со слова из списка (после вводных слов), в предложении не
меньше MIN_WORDS слов. Новым считается повод на строке, где в `events.log` прогона события нет: старое правило
(«?», обращение, термин, накопленная речь) её не будило. Список, вводные слова и исключения повторяют константы
домена (`QuestionStart` рядом с `WakePolicy`): правка одного без другого делает замер не про продукт.

python question_rule.py [--phrases] <группа>=<каталог встречи>[,<звук>]... - звук нужен для часов (WAV), без него
часы берутся по последней строке транскрипта. `--phrases` печатает новые поводы для разметки: текст встреч, в git
и доки не выносить.
"""
import re
import sys
import wave
from collections import defaultdict

MIN_WORDS = 3  # WakePolicy.MinQuestionWords

STARTS = {
    "как", "какой", "какая", "какое", "какие", "каким", "какую", "каких", "какими", "каком", "какого", "какому",
    "каков", "какова", "каково", "каковы", "почему", "зачем", "отчего", "где", "куда", "откуда", "когда", "сколько",
    "кто", "кого", "кому", "кем", "ком", "что", "чего", "чему", "чем", "чей", "чья", "чье", "чьи",
    "назови", "назовите", "перечисли", "перечислите", "объясни", "объясните", "поясни", "поясните", "раскрой",
    "раскройте", "расскажи", "расскажите", "опиши", "опишите", "сравни", "сравните", "приведи", "приведите",
}
LEADING = {"а", "и", "ну", "так", "вот", "хорошо", "ладно", "окей", "слушай", "слушайте"}
# Начала утверждений - кортежи слов подряд, без запятой («так, что …» - вводное слово и вопрос). Сверяются с началом
# предложения и после каждого вводного слова («ну как я …»).
EXCLUDED = [("так", "что"), ("так", "как"), ("вот", "что"), ("как", "бы"), ("как", "раз"), ("как", "я"), ("как", "мы"),
            ("когда", "я"), ("когда", "ты"), ("когда", "он")]
# Предлог перед вопросительным словом: «в каком …», «на основании каких …» - вопрос, если вопросительное слово вторым
# или третьим, а между ним и предлогом - не указательное слово («в том, что …» - утверждение).
PREPOSITIONS = {"в", "во", "на", "с", "со", "по", "для", "о", "об", "за", "из", "от", "к", "у", "при", "через", "про",
                "без", "до", "под", "над"}
DEMONSTRATIVES = {"том", "тот", "то", "той", "этом", "этот", "это", "этой", "так", "таком", "такой", "всем"}

SENTENCE = re.compile(r"[^.!?…:]+")
# Слово с дефисом - одно слово; запятая - отдельный знак, она разрывает связку.
TOKEN = re.compile(r"[^\W_]+(?:-[^\W_]+)*|,")


def new_rule(text):
    """Повод по новому правилу: предложение начинается со слова списка или со «<слово> ли»."""
    for sentence in SENTENCE.findall(text):
        words = after_leading([t.lower().replace("ё", "е") for t in TOKEN.findall(sentence)])
        if words is None or len(words) < MIN_WORDS:
            continue
        if words[0] in STARTS or words[1] == "ли":
            return True
        if words[0] in PREPOSITIONS and (words[1] in STARTS or
                                         (words[1] not in DEMONSTRATIVES and words[2] in STARTS)):
            return True
    return False


def after_leading(tokens):
    """Слова после вводных и запятых за ними; None - начало утверждения."""
    start = skip_commas(tokens, 0)
    while True:
        if any(tuple(tokens[start:start + len(e)]) == e for e in EXCLUDED):
            return None
        if start >= len(tokens) or tokens[start] not in LEADING:
            break
        start = skip_commas(tokens, start + 1)
    return [t for t in tokens[start:] if t != ","]


def skip_commas(tokens, start):
    """Запятая в начале предложения (распознавание ставит её после точки) связку не разрывает."""
    while start < len(tokens) and tokens[start] == ",":
        start += 1
    return start


def load(meeting):
    lines = []
    with open(f"{meeting}/transcript.md", encoding="utf-8") as f:
        for raw in f:
            number, _, rest = raw.rstrip("\n").split("\t", 2)
            stamp, _, body = rest.partition("] ")
            channel, _, text = body.partition(": ")
            lines.append((int(number), stamp.lstrip("["), channel, text))
    woken = set()
    with open(f"{meeting}/events.log", encoding="utf-8") as f:
        for raw in f:
            parts = raw.rstrip("\n").split("\t")
            if len(parts) >= 3 and parts[2] not in ("конец ответа", "конец записи"):
                woken.add(int(parts[1]))
    return lines, woken


def hours(lines, sound):
    if sound:
        with wave.open(sound) as w:
            return w.getnframes() / w.getframerate() / 3600
    h, m, s = (int(x) for x in lines[-1][1].split(":"))
    return (h * 3600 + m * 60 + s) / 3600


def main(argv):
    show = "--phrases" in argv
    groups = defaultdict(lambda: [0.0, 0, 0])
    for item in (a for a in argv if a != "--phrases"):
        group, _, spec = item.partition("=")
        meeting, _, sound = spec.partition(",")
        lines, woken = load(meeting)
        h = hours(lines, sound)
        fresh = [line for line in lines if line[0] not in woken and new_rule(line[3])]
        caught = [line for line in lines if new_rule(line[3])]
        print(f"{meeting.rsplit('/', 1)[-1]}\t{group}\t{h * 60:.1f} мин\tсобытий {len(woken)}\t"
              f"по правилу {len(caught)}\tновых {len(fresh)}\tв час {len(fresh) / h:.1f}")
        for g in (group, "все"):
            groups[g][0] += h
            groups[g][1] += len(fresh)
            groups[g][2] += len(woken)
        if show:
            for number, stamp, channel, text in fresh:
                print(f"  {number}\t[{stamp}] {channel}: {text}")
    for g, (h, fresh, woken) in groups.items():
        print(f"итого {g}: {h:.2f} ч, событий {woken} ({woken / h:.0f} в час), новых {fresh} ({fresh / h:.1f} в час)")


if __name__ == "__main__":
    main(sys.argv[1:])
