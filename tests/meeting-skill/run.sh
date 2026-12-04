#!/usr/bin/env bash
# Тесты скриптов скилла /meeting на синтетических файлах встречи во временном каталоге.
#
# Запускается из scripts/test.sh вместе с тестовыми приложениями .NET; итог — строка «итого: N, упало: M,
# пропущено: K», где N — прогнанные тесты. Ни одного прогнанного — провал: всё пропущенное зелёным не считается.
# Те же тесты идут в Git Bash (Claude Code для Windows): docs/development.md.
set -uo pipefail

work=$(mktemp -d)
export XDG_STATE_HOME="$work/state"

# Скрипты — копией без бита исполнения: так их получает плагин, установленный в кеш Claude Code, и скилл зовёт их
# через bash. Скрипт, который зовёт соседа напрямую, здесь падает.
bin="$work/scripts"
cp -r "$(dirname "$0")/../../plugins/meeting/skills/meeting/scripts" "$bin"
chmod -x "$bin"/*

# jq в репозитории не нужен нигде: в Git for Windows его нет, JSON читает current-field. Заглушка роняет любой
# вызов и там, где jq стоит (WSL разработчика, раннер GitHub).
mkdir -p "$work/no-jq"
printf '#!/usr/bin/env bash\necho "jq вызван: $*" >&2\nexit 127\n' > "$work/no-jq/jq"
chmod +x "$work/no-jq/jq"
export PATH="$work/no-jq:$PATH"

# Предел ожидания вывода: скрипт, который не отдал блок, роняет тест, а не вешает прогон.
LIMIT_SECONDS=5

watchers=()
passed=0
failed=0
skipped=0

stop_watchers() {
    for pid in "${watchers[@]}"; do kill "$pid" 2>/dev/null; done
    watchers=()
}

cleanup() {
    stop_watchers
    rm -rf "$work"
}
trap cleanup EXIT

new_meeting() {
    meeting=$(mktemp -d "$work/meeting.XXXX")
}

utterance() {
    printf '%s\t1762774261.%03d\t[00:00:%02d] Собеседники: фраза %s\n' "$1" "$1" "$1" "$1" >> "$meeting/transcript.md"
}

# Строка, которую процесс записи ещё не дописал: без перевода строки.
partial_utterance() {
    printf '%s\t1762774261.%03d\t[00:00:%02d] Собеседники: фра' "$1" "$1" "$1" >> "$meeting/transcript.md"
}

finish_utterance() {
    printf 'за %s\n' "$1" >> "$meeting/transcript.md"
}

event() {
    printf '1762774262.%03d\t%s\tвопрос\n' "$1" "$1" >> "$meeting/events.log"
}

end_of_recording() {
    printf '1762774263.000\t%s\tконец записи\n' "$1" >> "$meeting/events.log"
}

line() {
    printf '[00:00:%02d] Собеседники: фраза %s' "$1" "$1"
}

end_header() {
    printf 'конец записи\t1762774263.000\t%s' "$1"
}

event_header() {
    printf 'событие\t1762774262.%03d\tвопрос\t%s' "$1" "$1"
}

# start_watch <проект> <файл вывода>: meeting-watch в фоне из каталога проекта, как его запускает Monitor.
start_watch() {
    mkdir -p "$1"
    (cd "$1" && exec bash "$bin/meeting-watch" "$meeting") > "$2" 2>&1 &
    watch_pid=$!
    watchers+=("$watch_pid")
}

# attach_watch <каталог проекта> <файл вывода>: первое подключение. Вывода до первого события нет — ждём, пока
# meeting-watch сохранит состояние: строки и события после этого он не пропустит.
attach_watch() {
    local states="$XDG_STATE_HOME/meeting-assistant" before deadline=$((SECONDS + LIMIT_SECONDS))
    before=$(find "$states" -type f 2>/dev/null | wc -l)
    start_watch "$1" "$2"
    while [ "$(find "$states" -type f 2>/dev/null | wc -l)" -le "$before" ]; do
        [ $SECONDS -lt $deadline ] || { echo "meeting-watch не сохранил состояние"; return 1; }
        sleep 0.1
    done
}

stop_watch() {
    kill "$watch_pid" 2>/dev/null
    wait "$watch_pid" 2>/dev/null
}

# wait_lines <файл> <строк>: ждёт, пока в выводе наберётся столько строк, и ещё такт опроса — лишнее тоже видно.
wait_lines() {
    local deadline=$((SECONDS + LIMIT_SECONDS))
    while [ "$(wc -l < "$1")" -lt "$2" ] && [ $SECONDS -lt $deadline ]; do sleep 0.1; done
    sleep 0.7
}

# expect_output <файл> <ожидаемые строки...>
expect_output() {
    local file=$1
    shift
    local expected
    expected=$(printf '%s\n' "$@")
    wait_lines "$file" $#
    if [ "$(cat "$file")" != "$expected" ]; then
        printf 'ожидалось:\n%s\nполучено:\n%s\n' "$expected" "$(cat "$file")"
        return 1
    fi
}

# expect_exit <pid> <код>: процесс завершился сам с этим кодом в пределах ожидания.
expect_exit() {
    local deadline=$((SECONDS + LIMIT_SECONDS))
    while kill -0 "$1" 2>/dev/null && [ $SECONDS -lt $deadline ]; do sleep 0.1; done
    if kill -0 "$1" 2>/dev/null; then
        echo "процесс не завершился"
        return 1
    fi
    wait "$1"
    local code=$?
    [ "$code" -eq "$2" ] || { echo "код выхода $code вместо $2"; return 1; }
}

# current_json <файл> <id> <каталог>: current.json в том виде, в каком его пишет приложение (System.Text.Json):
# отступы, \ и " экранированы, кириллица как есть, без перевода строки в конце. Каталог — уже в виде JSON,
# если в нём нужны \uXXXX.
current_json() {
    local directory=${3//\\/\\\\}
    directory=${directory//\"/\\\"}
    printf '{\n  "id": "%s",\n  "name": "встреча",\n  "directory": "%s",\n  "startedAt": "2026-11-13T08:01:27.0395377+00:00"\n}' \
        "$2" "$directory" > "$1"
}

# Причина, по которой тест не идёт в этой оболочке; пусто — идёт.
skip_reason() {
    if [[ $OSTYPE == msys* || $OSTYPE == cygwin* ]]; then
        case $1 in
            install_*) echo "install-skill.sh — путь разработчика в WSL; в Windows скилл из рабочей копии — claude --plugin-dir" ;;
            linux*_*) echo "путь Linux (install.sh, окно эмулятора терминала, notify-send); в Windows — powershell.exe" ;;
            *_WhenSkillLinked_*) echo "ссылка на скилл — путь разработчика в WSL (install-skill.sh); ln -s Git Bash копирует" ;;
            *_WhenWindowClosed_*) echo "закрытие окна — через script(1) и псевдотерминал, в Git Bash их нет" ;;
            *) return 1 ;;
        esac
    else
        case $1 in
            *_WhenCalledByWindowsPath_* | *InGitBash_*) echo "только в Git Bash" ;;
            *) return 1 ;;
        esac
    fi
}

# Тест идёт в этой же оболочке, а не в подоболочке: иначе его фоновые meeting-watch не остановить.
run() {
    local name=$1 reason
    if reason=$(skip_reason "$name"); then
        skipped=$((skipped + 1))
        echo "skip  $name — $reason"
        return 0
    fi
    if "$name" > "$work/test.log" 2>&1; then
        passed=$((passed + 1))
        echo "ok    $name"
    else
        failed=$((failed + 1))
        printf 'FAIL  %s\n%s\n' "$name" "$(cat "$work/test.log")"
    fi
    stop_watchers
}

watch_WhenFirstAttached_GivesNothingUntilEventThenLinesFromStartWithoutPastEvents() {
    new_meeting
    utterance 1
    utterance 2
    event 2
    partial_utterance 3
    attach_watch "$work/project" "$work/out" || return 1
    sleep 1
    [ ! -s "$work/out" ] || { echo "вывод до события:"; cat "$work/out"; return 1; }

    finish_utterance 3
    event 3

    expect_output "$work/out" "$(event_header 3)" "$(line 1)" "$(line 2)" "$(line 3)"
}

watch_WhenEventArrives_GivesAllLinesSinceLastRead() {
    new_meeting
    utterance 1
    attach_watch "$work/project" "$work/out" || return 1

    utterance 2
    utterance 3
    event 3

    expect_output "$work/out" "$(event_header 3)" "$(line 1)" "$(line 2)" "$(line 3)"
}

watch_WhenLineUnfinished_GivesItWithNextEvent() {
    new_meeting
    attach_watch "$work/project" "$work/out" || return 1

    utterance 1
    partial_utterance 2
    event 1
    wait_lines "$work/out" 2
    finish_utterance 2
    utterance 3
    event 3

    expect_output "$work/out" "$(event_header 1)" "$(line 1)" "$(event_header 3)" "$(line 2)" "$(line 3)"
}

watch_WhenRestarted_GivesEventWrittenWhileDownOnce() {
    new_meeting
    attach_watch "$work/project" "$work/first" || return 1
    utterance 1
    event 1
    wait_lines "$work/first" 2
    stop_watch

    utterance 2
    event 2
    start_watch "$work/project" "$work/second"

    expect_output "$work/second" "$(event_header 2)" "$(line 2)"
}

watch_WhenEndOfRecording_GivesRemainingLinesAndExits() {
    new_meeting
    attach_watch "$work/project" "$work/out" || return 1

    utterance 1
    end_of_recording 1

    expect_output "$work/out" "$(end_header 1)" "$(line 1)" || return 1
    expect_exit "$watch_pid" 0
}

watch_WhenAttachedAfterEnd_GivesEndWithAllLinesAndExits() {
    new_meeting
    utterance 1
    utterance 2
    event 2
    utterance 3
    end_of_recording 3
    start_watch "$work/project" "$work/out"

    expect_exit "$watch_pid" 0 || return 1
    expect_output "$work/out" "$(end_header 3)" "$(line 1)" "$(line 2)" "$(line 3)"
}

watch_WhenRestartedAfterEnd_ExitsWithoutRepeatingLines() {
    new_meeting
    utterance 1
    attach_watch "$work/project" "$work/first" || return 1
    utterance 2
    end_of_recording 2
    expect_exit "$watch_pid" 0 || return 1

    start_watch "$work/project" "$work/second"

    expect_exit "$watch_pid" 0 || return 1
    expect_output "$work/second" "$(end_header 2)"
}

watch_WhenRestartedBeforeFirstEvent_GivesEarlierLinesWithFirstEvent() {
    new_meeting
    utterance 1
    event 1
    attach_watch "$work/project" "$work/first" || return 1
    stop_watch

    utterance 2
    event 2
    start_watch "$work/project" "$work/second"

    expect_output "$work/second" "$(event_header 2)" "$(line 1)" "$(line 2)" || return 1
    [ ! -s "$work/first" ] || { echo "первый запуск:"; cat "$work/first"; return 1; }
}

watch_WhenEventAheadOfTranscript_WaitsForItsLine() {
    new_meeting
    attach_watch "$work/project" "$work/out" || return 1

    event 1
    sleep 1
    utterance 1

    expect_output "$work/out" "$(event_header 1)" "$(line 1)"
}

watch_WhenTwoProjects_ReadIndependently() {
    new_meeting
    utterance 1
    attach_watch "$work/project-a" "$work/a" || return 1
    utterance 2
    event 2
    expect_output "$work/a" "$(event_header 2)" "$(line 1)" "$(line 2)" || return 1
    stop_watch

    attach_watch "$work/project-b" "$work/b" || return 1
    utterance 3
    event 3

    expect_output "$work/b" "$(event_header 3)" "$(line 1)" "$(line 2)" "$(line 3)"
}

# stub_paths [каталог] [ответ]: заглушка перевода путей под обоими именами — cygpath (Git Bash) и wslpath (WSL),
# так тест одинаков в обеих оболочках. Любой путь переводит в ответ (по умолчанию — каталог встречи), аргументы
# дописывает в paths.calls.
stub_paths() {
    local dir=${1:-$work/stub} answer=${2:-$meeting} name
    mkdir -p "$dir"
    rm -f "$work/paths.calls"
    for name in cygpath wslpath; do
        printf '#!/usr/bin/env bash\necho "$*" >> "%s/paths.calls"\necho "%s"\n' "$work" "$answer" > "$dir/$name"
        chmod +x "$dir/$name"
    done
}

dir_WhenCurrentHasWindowsPath_TranslatesIt() {
    new_meeting
    stub_paths
    mkdir -p "$work/root"
    printf '{ "directory": "D:\\\\meetings\\\\2026-11-10_10-00-00_x" }\n' > "$work/root/current.json"

    local got
    got=$(PATH="$work/stub:$PATH" MEETINGS_ROOT="$work/root" bash "$bin/meeting-dir") || return 1

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
    grep -qxF -- '-u D:\meetings\2026-11-10_10-00-00_x' "$work/paths.calls" || { cat "$work/paths.calls"; return 1; }
}

dir_WhenCurrentHasPosixPath_TakesItAsIs() {
    new_meeting
    mkdir -p "$work/posix-root"
    current_json "$work/posix-root/current.json" x "$meeting"

    local got
    got=$(MEETINGS_ROOT="$work/posix-root" bash "$bin/meeting-dir") || return 1

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
}

# Приложение пишет символы вне BMP суррогатной парой \uXXXX\uXXXX, кириллицу — как есть; \u — по байту UTF-8
# от одного до четырёх.
dir_WhenCurrentHasEscapedWindowsPath_UnescapesIt() {
    new_meeting
    stub_paths
    mkdir -p "$work/escaped-root"
    printf '{\n  "id": "x",\n  "directory": "D:\\\\Мои встречи\\\\2026_x \\uD83D\\uDE00 \\u0436 \\u2028 \\u0041",\n  "startedAt": "2026"\n}' \
        > "$work/escaped-root/current.json"

    local got
    got=$(PATH="$work/stub:$PATH" MEETINGS_ROOT="$work/escaped-root" bash "$bin/meeting-dir") || return 1

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
    grep -qxF -- "-u D:\\Мои встречи\\2026_x 😀 ж "$'\xe2\x80\xa8'" A" "$work/paths.calls" || { cat "$work/paths.calls"; return 1; }
}

# В Git Bash путь Windows из current.json открывается как есть, без wslpath.
dir_WhenWindowsPathInGitBash_OpensItAsIs() {
    new_meeting
    mkdir -p "$work/gitbash-root"
    current_json "$work/gitbash-root/current.json" x "$(cygpath -w "$meeting")"

    local got
    got=$(MEETINGS_ROOT="$work/gitbash-root" bash "$bin/meeting-dir") || return 1

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
}

dir_WhenCurrentHasEscapedQuotesAndSlashes_TakesDirectoryWhole() {
    local quoted="$work/встреча \"a\" b"
    mkdir -p "$quoted" "$work/quoted-root"
    local escaped=${quoted//\"/\\\"}
    escaped=${escaped//\//\\/}
    printf '{\n  "id": "x",\n  "directory": "%s",\n  "name": "после"\n}' "$escaped" > "$work/quoted-root/current.json"

    local got
    got=$(MEETINGS_ROOT="$work/quoted-root" bash "$bin/meeting-dir") || return 1

    [ "$got" = "$quoted" ] || { echo "получено: $got"; return 1; }
}

dir_WhenArgumentGiven_TranslatesWindowsPathWithoutCurrent() {
    new_meeting
    stub_paths

    local got
    got=$(PATH="$work/stub:$PATH" MEETINGS_ROOT="" bash "$bin/meeting-dir" 'D:\meetings\x') || return 1

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
}

# Заглушка powershell.exe для корня встреч из Windows: без аргумента переменной нет (пустой вывод), с аргументом —
# её значение, с переводом строки Windows, как его печатает PowerShell.
stub_reg() {
    mkdir -p "$work/stub-reg"
    printf '%s\r\n' "${1:-}" > "$work/reg.out"
    printf '#!/usr/bin/env bash\ncat "%s/reg.out"\n' "$work" > "$work/stub-reg/powershell.exe"
    chmod +x "$work/stub-reg/powershell.exe"
}

dir_WhenRootNotSet_ExitsAsNotInstalled() {
    stub_reg
    local code=0
    PATH="$work/stub-reg:$PATH" MEETINGS_ROOT="" bash "$bin/meeting-dir" > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
}

dir_WhenRootOnlyInWindows_TakesItFromRegistry() {
    new_meeting
    stub_reg 'D:\Мои встречи'
    stub_paths "$work/stub" "$work/registry-root"
    mkdir -p "$work/registry-root"
    current_json "$work/registry-root/current.json" x "$meeting"

    local got
    got=$(PATH="$work/stub-reg:$work/stub:$PATH" MEETINGS_ROOT="" bash "$bin/meeting-dir") || return 1

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
    grep -qxF -- '-u D:\Мои встречи' "$work/paths.calls" || { cat "$work/paths.calls"; return 1; }
}

dir_WhenMeetingsRootSet_PrefersItOverRegistry() {
    new_meeting
    stub_reg "$work/registry-only"
    mkdir -p "$work/registry-only" "$work/own-root"
    echo '{ "directory": "/nonexistent" }' > "$work/registry-only/current.json"
    current_json "$work/own-root/current.json" x "$meeting"

    local got
    got=$(PATH="$work/stub-reg:$PATH" MEETINGS_ROOT="$work/own-root" bash "$bin/meeting-dir") || return 1

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
}

dir_WhenRootIsWindowsPath_TranslatesIt() {
    new_meeting
    stub_paths "$work/stub" "$work/win-root"
    mkdir -p "$work/win-root"
    current_json "$work/win-root/current.json" x "$meeting"

    local got
    got=$(PATH="$work/stub:$PATH" MEETINGS_ROOT='D:\meetings' bash "$bin/meeting-dir") || return 1

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
}

dir_WhenCurrentHasNoDirectory_Fails() {
    mkdir -p "$work/broken-root"
    echo '{}' > "$work/broken-root/current.json"
    if MEETINGS_ROOT="$work/broken-root" bash "$bin/meeting-dir" > /dev/null 2>&1; then
        echo "отказа нет"
        return 1
    fi
}

dir_WhenNoCurrent_Fails() {
    mkdir -p "$work/empty-root"
    if MEETINGS_ROOT="$work/empty-root" bash "$bin/meeting-dir" > /dev/null 2>&1; then
        echo "отказа нет"
        return 1
    fi
}

# Заглушка powershell.exe для meeting-start: время открытия окна (нс) пишет в start.launched, переданные имя, словарь,
# корень, экран и метку - в start.args; если
# подготовлен start.next - через секунду кладёт его в current.json корня и отметку session с меткой в каталог этой
# встречи, как окно по «Начать запись» (при start.nomark - без отметки, как окно, не знающее метки); если подготовлен
# start.foreign - кладёт его в current.json раньше, как встреча окна другой сессии; если подготовлен start.closed -
# через секунду кладёт window-closed с меткой, как окно, закрытое без старта.
stub_start() {
    rm -rf "$work/stub-start" "$work/start.args" "$work/start.launched" "$work/start.next" "$work/start.closed" \
        "$work/start.nomark" "$work/start.foreign" "$work/start-root/window-closed"
    mkdir -p "$work/stub-start" "$work/start-root"
    cat > "$work/stub-start/powershell.exe" <<EOF
#!/usr/bin/env bash
date +%s%N > "$work/start.launched"
printf '%s\n%s\n%s\n%s\n%s\n' "\$MEETING_START_NAME" "\$MEETING_START_GLOSSARY" "\$MEETING_START_ROOT" "\$MEETING_START_SCREEN" \
    "\$MEETING_START_SESSION" > "$work/start.args"
delay=1
if [ -f "$work/start.foreign" ]; then
    ( sleep 1; cp "$work/start.foreign" "$work/start-root/current.json" ) > /dev/null 2>&1 &
    # Своя встреча - позже паузы встречи без отметки (UNMARKED_SECONDS): чужая держится в current.json, как вживую.
    delay=5
fi
if [ -f "$work/start.next" ]; then
    (
        sleep "\$delay"
        [ -f "$work/start.nomark" ] ||
            printf '%s' "\$MEETING_START_SESSION" > "\$(bash "$bin/current-field" "$work/start.next" directory)/session"
        cp "$work/start.next" "$work/start-root/current.json"
    ) > /dev/null 2>&1 &
fi
[ ! -f "$work/start.closed" ] ||
    ( sleep 1; printf '%s' "\$MEETING_START_SESSION" > "$work/start-root/window-closed" ) > /dev/null 2>&1 &
EOF
    chmod +x "$work/stub-start/powershell.exe"
    echo '{ "id": "previous", "directory": "'"$work"'" }' > "$work/start-root/current.json"
}

start_WhenNewMeetingAppears_PrintsItsDirectoryAndPassesName() {
    new_meeting
    stub_start
    current_json "$work/start.next" new "$meeting"

    local got taken
    got=$(PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=5 \
        timeout 15 bash "$bin/meeting-start" 'Встреча с партнёром') || return 1
    taken=$((($(date +%s%N) - $(cat "$work/start.launched")) / 1000000))

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
    # Встреча со своей отметкой берётся сразу, без паузы встречи без отметки: заглушка кладёт её через секунду после
    # открытия окна, пауза дала бы ещё 2-3 с. Отсчёт - от открытия окна, без запуска скрипта до него.
    [ "$taken" -lt 2500 ] || { echo "ждал паузу: $taken мс от открытия окна"; return 1; }
    [ "$(head -1 "$work/start.args")" = 'Встреча с партнёром' ] || { cat "$work/start.args"; return 1; }

    # Окну передан тот корень, где ждали встречу, — в виде, понятном Windows.
    [ "$(sed -n 3p "$work/start.args")" = "$(windows_path "$work/start-root")" ] || { cat "$work/start.args"; return 1; }
    [[ $(sed -n 5p "$work/start.args") =~ ^[0-9a-f]{16}$ ]] || { echo "метка:"; cat "$work/start.args"; return 1; }
}

# Встреча, начатая в окне другой сессии, пока человек выбирает устройства, - не своя: ждём встречу своего окна. Её
# отметка, как у настоящего окна, появляется позже current.json - встреча без отметки не берётся сразу.
start_WhenOtherWindowMeetingStartsFirst_WaitsForOwnMeeting() {
    local foreign got
    foreign=$(mktemp -d "$work/meeting.XXXX")
    new_meeting
    stub_start
    current_json "$work/start.foreign" foreign "$foreign"
    current_json "$work/start.next" own "$meeting"
    ( sleep 1.5; printf ffffffffffffffff > "$foreign/session" ) &
    watchers+=($!)

    got=$(PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=10 \
        timeout 15 bash "$bin/meeting-start" 'x') || return 1
    [ "$got" = "$meeting" ] || { echo "получено: $got, чужая: $foreign"; return 1; }
}

# Окно старее скилла (запуск под MEETING_ANY_APP_VERSION=1) метки не знает: его встреча берётся и без отметки.
start_WhenMeetingHasNoSessionMark_TakesItAfterPause() {
    local got
    new_meeting
    stub_start
    current_json "$work/start.next" new "$meeting"
    touch "$work/start.nomark"

    got=$(PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=10 \
        timeout 15 bash "$bin/meeting-start" 'x') || return 1
    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
}

# Метка - своя у каждого запуска: по ней сессия отличает свои окна от окон другой сессии.
start_WhenStartedTwice_PassesDifferentSessions() {
    local first
    new_meeting
    stub_start
    current_json "$work/start.next" first "$meeting"
    PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=5 \
        timeout 15 bash "$bin/meeting-start" 'x' > /dev/null || return 1
    first=$(sed -n 5p "$work/start.args")

    stub_start
    current_json "$work/start.next" second "$meeting"
    PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=5 \
        timeout 15 bash "$bin/meeting-start" 'x' > /dev/null || return 1
    [ -n "$first" ] && [ "$first" != "$(sed -n 5p "$work/start.args")" ] || { echo "метки: $first"; cat "$work/start.args"; return 1; }
}

start_WhenNoNewMeeting_FailsInsteadOfTakingPrevious() {
    stub_start

    local got
    if got=$(PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=2 \
        timeout 15 bash "$bin/meeting-start" 'x' 2> "$work/start.err"); then
        echo "отказа нет, получено: $got"
        return 1
    fi
    [ -z "$got" ] || { echo "напечатана прошлая встреча: $got"; return 1; }
    grep -q 'не началась' "$work/start.err" || { cat "$work/start.err"; return 1; }
}

start_WhenWindowClosedWithoutStart_ExitsWithCode5BeforeTimeout() {
    stub_start
    touch "$work/start.closed"

    local code=0 started=$SECONDS
    PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=30 \
        timeout 40 bash "$bin/meeting-start" 'x' > /dev/null 2> "$work/start.err" || code=$?
    [ "$code" -eq 5 ] || { echo "код: $code"; cat "$work/start.err"; return 1; }
    [ $((SECONDS - started)) -lt 10 ] || { echo "ждал срок: $((SECONDS - started)) с"; return 1; }
}

# Отметка закрытия чужого или прошлого окна (другая метка, пустая - окно без метки) не обрывает запуск и остаётся:
# её может ждать meeting-next другой сессии.
start_WhenOtherWindowClosedMarkLeft_WaitsForMeetingAndKeepsMark() {
    local mark got
    for mark in '' 'ffffffffffffffff'; do
        new_meeting
        stub_start
        current_json "$work/start.next" "new${#mark}" "$meeting"
        printf '%s' "$mark" > "$work/start-root/window-closed"

        got=$(PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=5 \
            timeout 15 bash "$bin/meeting-start" 'x') || { echo "отметка «$mark»"; return 1; }
        [ "$got" = "$meeting" ] || { echo "отметка «$mark», получено: $got"; return 1; }
        [ -f "$work/start-root/window-closed" ] && [ "$(cat "$work/start-root/window-closed")" = "$mark" ] ||
            { echo "отметка «$mark» снята или изменена"; return 1; }
    done
}

start_WhenGlossaryGiven_PassesItAndRootAsWindowsPaths() {
    new_meeting
    stub_start
    current_json "$work/start.next" new "$meeting"
    stub_paths "$work/stub-start" 'C:\Windows-путь'
    touch "$work/glossary.txt"

    PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=5 \
        timeout 15 bash "$bin/meeting-start" 'x' "$work/glossary.txt" > /dev/null || return 1

    [ "$(sed -n 2p "$work/start.args")" = 'C:\Windows-путь' ] && [ "$(sed -n 3p "$work/start.args")" = 'C:\Windows-путь' ] ||
        { cat "$work/start.args"; return 1; }
    grep -qxF -- "-w $work/glossary.txt" "$work/paths.calls" && grep -qxF -- "-w $work/start-root" "$work/paths.calls" ||
        { cat "$work/paths.calls"; return 1; }
}

start_WhenScreenGiven_PassesItToWindow() {
    local args expected
    for args in '' '--screen' '--screen 2' 'словарь.txt --screen'; do
        new_meeting
        stub_start
        current_json "$work/start.next" "new${#args}" "$meeting"
        touch "$work/словарь.txt"
        case $args in
            '') expected='' ;;
            *2) expected=2 ;;
            *) expected=on ;;
        esac
        # shellcheck disable=SC2086 # ключи — словами
        (cd "$work" && PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=5 \
            timeout 15 bash "$bin/meeting-start" 'x' $args > /dev/null) || { echo "аргументы: $args"; return 1; }
        [ "$(sed -n 4p "$work/start.args")" = "$expected" ] || { echo "аргументы: $args"; cat "$work/start.args"; return 1; }
        [ "$(head -1 "$work/start.args")" = x ] || { echo "аргументы: $args"; cat "$work/start.args"; return 1; }
    done
}

# Уведомления включает переключатель окна: ключ --notify прошлых версий — отказ, а не молчаливое «без уведомлений».
start_WhenNotifyGiven_RefusesAsUnknownKeyWithoutWindow() {
    stub_start

    local code=0
    PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=2 \
        timeout 15 bash "$bin/meeting-start" 'x' --notify > /dev/null 2> "$work/start.err" || code=$?
    [ "$code" -eq 2 ] || { echo "код: $code"; cat "$work/start.err"; return 1; }
    [ ! -f "$work/start.args" ] || { echo "окно открыто"; return 1; }
}

start_WhenAppNotInstalled_ExitsAsNotInstalledWithoutWaiting() {
    stub_start
    printf 'exit 3\n' >> "$work/stub-start/powershell.exe"

    local code=0
    PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=10 \
        timeout 5 bash "$bin/meeting-start" 'x' > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
}

start_WhenRootNotSet_ExitsAsNotInstalled() {
    stub_reg
    local code=0
    PATH="$work/stub-reg:$PATH" MEETINGS_ROOT="" timeout 5 bash "$bin/meeting-start" 'x' > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
}

NEXT_SESSION=0123456789abcdef

# next_setup: корень встреч next-root, законченная встреча окна сессии $finished с меткой NEXT_SESSION, current.json
# всё ещё указывает на неё - как сразу после «Остановить запись».
next_setup() {
    rm -rf "$work/next-root" "$work/next.out" "$work/next.out.code"
    mkdir -p "$work/next-root"
    finished=$(mktemp -d "$work/meeting.XXXX")
    printf '%s' "$NEXT_SESSION" > "$finished/session"
    current_json "$work/next-root/current.json" finished "$finished"
}

# next_meeting <метка>: каталог новой встречи в $next, с отметкой session (пустая метка - без отметки).
next_meeting() {
    next=$(mktemp -d "$work/meeting.XXXX")
    [ -z "$1" ] || printf '%s' "$1" > "$next/session"
}

# Встреча начата: current.json указывает на $next.
next_started() {
    current_json "$work/next-root/current.json" "started-$RANDOM" "$next"
}

# run_next [срок] [PATH]: meeting-next для $finished в фоне; вывод - next.out, код выхода - next.out.code.
run_next() {
    ( PATH="${2:-$PATH}" MEETINGS_ROOT="$work/next-root" MEETING_NEXT_TIMEOUT=${1:-20} \
        timeout 30 bash "$bin/meeting-next" "$finished" > "$work/next.out" 2> "$work/next.out.err"
      echo $? > "$work/next.out.code" ) &
    watchers+=($!)
}

# next_exit <секунд>: скрипт вышел за этот срок кодом 0.
next_exit() {
    local polls=$(($1 * 10))
    while [ ! -f "$work/next.out.code" ] && [ "$polls" -gt 0 ]; do
        sleep 0.1
        polls=$((polls - 1))
    done
    [ -f "$work/next.out.code" ] || { echo "не вышел за $1 с"; return 1; }
    [ "$(cat "$work/next.out.code")" = 0 ] || { echo "код: $(cat "$work/next.out.code")"; cat "$work/next.out.err"; return 1; }
}

next_running() {
    [ ! -f "$work/next.out.code" ] || { echo "вышел раньше времени, вывод: $(cat "$work/next.out")"; return 1; }
}

next_WhenFinishedMeetingHasNoSession_ExitsAtOnceWithoutOutput() {
    next_setup
    rm "$finished/session"
    run_next
    next_exit 3 || return 1
    [ ! -s "$work/next.out" ] || { echo "вывод: $(cat "$work/next.out")"; return 1; }
}

next_WhenOwnMeetingStarts_PrintsItsDirectory() {
    next_setup
    run_next
    sleep 1
    next_running || return 1
    next_meeting "$NEXT_SESSION"
    next_started
    next_exit 5 || return 1
    [ "$(cat "$work/next.out")" = "$next" ] || { echo "вывод: $(cat "$work/next.out")"; return 1; }
}

# Окно пишет отметку session после current.json: встреча без отметки ещё может оказаться своей.
next_WhenSessionMarkWrittenAfterCurrentJson_PrintsDirectory() {
    next_setup
    run_next
    next_meeting ''
    next_started
    sleep 1.5
    next_running || return 1
    printf '%s' "$NEXT_SESSION" > "$next/session"
    next_exit 5 || return 1
    [ "$(cat "$work/next.out")" = "$next" ] || { echo "вывод: $(cat "$work/next.out")"; return 1; }
}

next_WhenOtherMeetingsStart_KeepsWaitingForOwn() {
    next_setup
    run_next
    next_meeting ffffffffffffffff
    next_started
    sleep 1
    next_meeting ''
    next_started
    sleep 1
    next_running || return 1
    next_meeting "$NEXT_SESSION"
    next_started
    next_exit 5 || return 1
    [ "$(cat "$work/next.out")" = "$next" ] || { echo "вывод: $(cat "$work/next.out")"; return 1; }
}

next_WhenOwnWindowClosed_ExitsWithoutOutput() {
    next_setup
    run_next
    sleep 1
    printf '%s' "$NEXT_SESSION" > "$work/next-root/window-closed"
    next_exit 5 || return 1
    [ ! -s "$work/next.out" ] || { echo "вывод: $(cat "$work/next.out")"; return 1; }
}

next_WhenOtherWindowClosed_KeepsWaiting() {
    next_setup
    run_next
    printf '' > "$work/next-root/window-closed"
    sleep 1
    printf ffffffffffffffff > "$work/next-root/window-closed"
    sleep 1
    next_running || return 1
    next_meeting "$NEXT_SESSION"
    next_started
    next_exit 5 || return 1
    [ "$(cat "$work/next.out")" = "$next" ] || { echo "вывод: $(cat "$work/next.out")"; return 1; }
}

# Пока сессия была занята, «Новую встречу» успели начать и закрыть: встреча важнее отметки закрытия.
next_WhenOwnMeetingAndOwnClosedMarkBothThere_PrintsMeeting() {
    next_setup
    next_meeting "$NEXT_SESSION"
    next_started
    printf '%s' "$NEXT_SESSION" > "$work/next-root/window-closed"
    run_next
    next_exit 5 || return 1
    [ "$(cat "$work/next.out")" = "$next" ] || { echo "вывод: $(cat "$work/next.out")"; return 1; }
}

# current.json всё ещё на законченной встрече (своя метка): это не следующая встреча.
next_WhenNothingNewUntilTimeout_ExitsWithoutOutput() {
    next_setup
    local started=$SECONDS
    run_next 2
    next_exit 8 || return 1
    [ ! -s "$work/next.out" ] || { echo "вывод: $(cat "$work/next.out")"; return 1; }
    [ $((SECONDS - started)) -ge 2 ] || { echo "вышел раньше срока"; return 1; }
}

# Каталог законченной встречи в другом написании (косая в конце) - всё та же встреча, а не следующая.
next_WhenFinishedGivenWithTrailingSlash_DoesNotTakeItAsNext() {
    next_setup
    finished="$finished/"
    run_next 2
    next_exit 8 || return 1
    [ ! -s "$work/next.out" ] || { echo "вывод: $(cat "$work/next.out")"; return 1; }
}

# Процесс записи под Windows пишет в current.json путь Windows: каталог печатается в виде этой оболочки.
next_WhenCurrentHasWindowsPath_PrintsLocalDirectory() {
    next_setup
    next_meeting "$NEXT_SESSION"
    stub_paths "$work/stub-next" "$next"
    run_next 20 "$work/stub-next:$PATH"
    sleep 0.5
    current_json "$work/next-root/current.json" windows 'D:\meetings\2026-12-04_10-00-00_x'
    next_exit 5 || return 1
    [ "$(cat "$work/next.out")" = "$next" ] || { echo "вывод: $(cat "$work/next.out")"; return 1; }
    grep -qxF -- '-u D:\meetings\2026-12-04_10-00-00_x' "$work/paths.calls" || { cat "$work/paths.calls"; return 1; }
}

# Заглушка powershell.exe для meeting-refine: пишет каталог, переданный окну, в refine.args.
stub_refine() {
    rm -rf "$work/stub-refine" "$work/refine.args"
    mkdir -p "$work/stub-refine"
    printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$MEETING_REFINE_DIR" > "%s/refine.args"\n' "$work" > "$work/stub-refine/powershell.exe"
    chmod +x "$work/stub-refine/powershell.exe"
}

windows_path() {
    if command -v cygpath > /dev/null; then
        cygpath -w "$1"
    elif command -v wslpath > /dev/null; then
        wslpath -w "$1"
    else
        printf '%s\n' "$1"
    fi
}

# Только cygpath, как в Git Bash: в WSL рядом настоящий wslpath, и путь от него заглушку не обманет.
refine_WhenCygpathPresent_PassesItsWindowsPathToWindow() {
    new_meeting
    end_of_recording 0
    stub_refine
    stub_paths "$work/stub-paths" 'C:\встречи\x'
    rm "$work/stub-paths/wslpath"

    local got
    got=$(PATH="$work/stub-refine:$work/stub-paths:$PATH" timeout 5 bash "$bin/meeting-refine" "$meeting") || return 1

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
    [ "$(cat "$work/refine.args")" = 'C:\встречи\x' ] || { cat "$work/refine.args"; return 1; }
    grep -qxF -- "-w $meeting" "$work/paths.calls" || { cat "$work/paths.calls"; return 1; }
}

# Claude Code в Windows называет каталог скилла путём Windows: скрипт, вызванный по нему, находит соседей
# (dirname Git Bash делит путь и по \).
scripts_WhenCalledByWindowsPath_FindNeighbours() {
    new_meeting
    end_of_recording 0
    local scripts got
    scripts=$(cygpath -w "$bin")

    mkdir -p "$work/backslash-root"
    current_json "$work/backslash-root/current.json" x "$meeting"
    got=$(MEETINGS_ROOT="$work/backslash-root" bash "$scripts\\meeting-dir") || return 1
    [ "$got" = "$meeting" ] || { echo "meeting-dir: $got"; return 1; }

    stub_refine
    got=$(PATH="$work/stub-refine:$PATH" timeout 5 bash "$scripts\\meeting-refine" "$meeting") || return 1
    [ "$got" = "$meeting" ] || { echo "meeting-refine: $got"; return 1; }

    stub_start
    current_json "$work/start.next" new "$meeting"
    got=$(PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=5 \
        timeout 15 bash "$scripts\\meeting-start" 'x') || return 1
    [ "$got" = "$meeting" ] || { echo "meeting-start: $got"; return 1; }
}

refine_WhenFinishedMeetingGiven_OpensWindowForItAndPrintsIt() {
    new_meeting
    utterance 1
    end_of_recording 1
    stub_refine

    local got
    got=$(PATH="$work/stub-refine:$PATH" timeout 5 bash "$bin/meeting-refine" "$meeting") || return 1

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
    [ "$(cat "$work/refine.args")" = "$(windows_path "$meeting")" ] || { cat "$work/refine.args"; return 1; }
}

refine_WhenNoDirectoryGiven_TakesCurrentMeeting() {
    new_meeting
    end_of_recording 0
    stub_refine
    mkdir -p "$work/refine-root"
    current_json "$work/refine-root/current.json" x "$meeting"

    local got
    got=$(PATH="$work/stub-refine:$PATH" MEETINGS_ROOT="$work/refine-root" timeout 5 bash "$bin/meeting-refine") || return 1

    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
    [ "$(cat "$work/refine.args")" = "$(windows_path "$meeting")" ] || { cat "$work/refine.args"; return 1; }
}

refine_WhenRecordingNotFinished_RefusesWithoutWindow() {
    new_meeting
    utterance 1
    event 1
    stub_refine

    if PATH="$work/stub-refine:$PATH" timeout 5 bash "$bin/meeting-refine" "$meeting" > /dev/null 2> "$work/refine.err"; then
        echo "отказа нет"
        return 1
    fi
    [ ! -f "$work/refine.args" ] || { echo "окно открыто"; return 1; }
    grep -q 'не закончена' "$work/refine.err" || { cat "$work/refine.err"; return 1; }
}

refine_WhenAppNotInstalled_ExitsAsNotInstalled() {
    new_meeting
    end_of_recording 0
    stub_refine
    printf 'exit 3\n' >> "$work/stub-refine/powershell.exe"

    local code=0
    PATH="$work/stub-refine:$PATH" timeout 5 bash "$bin/meeting-refine" "$meeting" > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
}

refine_WhenRootNotSet_ExitsAsNotInstalled() {
    stub_reg
    local code=0
    PATH="$work/stub-reg:$PATH" MEETINGS_ROOT="" timeout 5 bash "$bin/meeting-refine" > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
}

# plugin_copy <версия>: скрипты скилла в раскладке плагина, как их ставит Claude Code, — plugin.json тремя
# каталогами выше скриптов. Скрипты — в $work/plugin/skills/meeting/scripts.
plugin_copy() {
    rm -rf "$work/plugin"
    mkdir -p "$work/plugin/.claude-plugin" "$work/plugin/skills/meeting"
    cp -r "$bin" "$work/plugin/skills/meeting/scripts"
    printf '{\n  "name": "meeting",\n  "version": "%s",\n  "description": "x"\n}\n' "$1" > "$work/plugin/.claude-plugin/plugin.json"
}

# stub_app_version <каталог> <версия>: вызов powershell.exe с --version (сверка) отвечает версией строкой Windows
# (\r\n) и кодом STUB_VERSION_CODE, вызов дописывается в version.calls; остальные вызовы (окно) идут в заглушку,
# которая уже лежала в каталоге.
stub_app_version() {
    mkdir -p "$1"
    [ ! -f "$1/powershell.exe" ] || mv "$1/powershell.exe" "$1/window.stub"
    rm -f "$work/version.calls"
    printf '%s\r\n' "$2" > "$1/app.version"
    cat > "$1/powershell.exe" <<EOF
#!/usr/bin/env bash
case "\$*" in
    *--version*) echo x >> "$work/version.calls"; cat "$1/app.version"; exit \${STUB_VERSION_CODE:-0} ;;
esac
[ ! -f "$1/window.stub" ] || exec bash "$1/window.stub" "\$@"
EOF
    chmod +x "$1/powershell.exe"
}

# check_version <приложение> <плагин>: сверка из копии плагина; код — в version.code, отказ — в version.err.
check_version() {
    plugin_copy "$2"
    rm -rf "$work/stub-version"
    stub_app_version "$work/stub-version" "$1"
    local code=0
    PATH="$work/stub-version:$PATH" timeout 5 bash "$work/plugin/skills/meeting/scripts/check-app-version" \
        > /dev/null 2> "$work/version.err" || code=$?
    echo "$code" > "$work/version.code"
}

appversion_WhenAppOlderThanPlugin_RefusesWithBothVersions() {
    local pair app plugin
    for pair in '0.2.9 0.2.10' '0.1.9 0.2.0' '0.9.9 1.0.0' '0.2.3 0.2.4' '0.2.08 0.2.9'; do
        app=${pair% *} plugin=${pair#* }
        check_version "$app" "$plugin"
        [ "$(cat "$work/version.code")" -eq 4 ] || { echo "$pair: код $(cat "$work/version.code")"; return 1; }
        grep -qF "записи $app старее скилла $plugin." "$work/version.err" && grep -q 'meeting-install' "$work/version.err" ||
            { echo "$pair:"; cat "$work/version.err"; return 1; }
    done
}

appversion_WhenAppSameOrNewerOrDevBuild_Passes() {
    local pair
    for pair in '0.2.4 0.2.4' '0.2.10 0.2.9' '1.0.0 0.9.9' '0.3.0 0.2.9' '0.0.0-dev 0.2.4'; do
        check_version "${pair% *}" "${pair#* }"
        [ "$(cat "$work/version.code")" -eq 0 ] || { echo "$pair: код $(cat "$work/version.code")"; cat "$work/version.err"; return 1; }
        [ -f "$work/version.calls" ] || { echo "$pair: версию не спросили"; return 1; }
    done
}

appversion_WhenVersionNotRecognized_RefusesWithCode4() {
    local app
    for app in '' '0.2' 'meeting 0.2.4' '0.2.4-beta'; do
        check_version "$app" 0.2.4
        [ "$(cat "$work/version.code")" -eq 4 ] || { echo "«$app»: код $(cat "$work/version.code")"; return 1; }
        grep -q 'не распознать' "$work/version.err" || { echo "«$app»:"; cat "$work/version.err"; return 1; }
    done
}

appversion_WhenAnyVersionAllowed_PassesWithoutAsking() {
    plugin_copy 0.2.4
    rm -rf "$work/stub-version"
    stub_app_version "$work/stub-version" 0.1.0

    PATH="$work/stub-version:$PATH" MEETING_ANY_APP_VERSION=1 timeout 5 \
        bash "$work/plugin/skills/meeting/scripts/check-app-version" || return 1
    [ ! -f "$work/version.calls" ] || { echo "версию спросили"; return 1; }
}

appversion_WhenAppNotInstalled_ExitsAsNotInstalled() {
    STUB_VERSION_CODE=3 check_version '' 0.2.4
    [ "$(cat "$work/version.code")" -eq 3 ] || { echo "код: $(cat "$work/version.code")"; return 1; }
}

appversion_WhenVersionQueryFails_RefusesWithCode1() {
    STUB_VERSION_CODE=1 check_version 0.2.4 0.2.4
    [ "$(cat "$work/version.code")" -eq 1 ] || { echo "код: $(cat "$work/version.code")"; return 1; }
    grep -q 'не узнать' "$work/version.err" || { cat "$work/version.err"; return 1; }
}

# Предрелиз плагина (не X.Y.Z) — сравнивать не по чему.
appversion_WhenPluginVersionNotRelease_PassesWithoutAsking() {
    check_version 0.0.1 0.3.0-rc.1
    [ "$(cat "$work/version.code")" -eq 0 ] || { echo "код: $(cat "$work/version.code")"; cat "$work/version.err"; return 1; }
    [ ! -f "$work/version.calls" ] || { echo "версию спросили"; return 1; }
}

# Подключение к идущей встрече версию не сверяет: обновить приложение во время записи нельзя.
dir_WhenPluginNewerThanApp_DoesNotAskVersion() {
    new_meeting
    plugin_copy 0.2.5
    rm -rf "$work/stub-version"
    stub_app_version "$work/stub-version" 0.0.1
    mkdir -p "$work/dir-root"
    current_json "$work/dir-root/current.json" x "$meeting"

    local got
    got=$(PATH="$work/stub-version:$PATH" MEETINGS_ROOT="$work/dir-root" timeout 5 \
        bash "$work/plugin/skills/meeting/scripts/meeting-dir") || return 1
    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
    [ ! -f "$work/version.calls" ] || { echo "версию спросили"; return 1; }
}

# Скилл вне плагина (скрипты без plugin.json тремя каталогами выше) — сравнивать не с чем.
appversion_WhenNoPluginManifest_PassesWithoutAsking() {
    rm -rf "$work/stub-version"
    stub_app_version "$work/stub-version" 0.0.1

    PATH="$work/stub-version:$PATH" timeout 5 bash "$bin/check-app-version" || return 1
    [ ! -f "$work/version.calls" ] || { echo "версию спросили"; return 1; }
}

# Путь разработчика: скилл — ссылкой на каталог скилла в рабочей копии (install-skill.sh).
appversion_WhenSkillLinked_FindsPluginManifest() {
    plugin_copy 0.2.5
    rm -rf "$work/stub-version" "$work/linked"
    stub_app_version "$work/stub-version" 0.2.4
    mkdir -p "$work/linked/skills"
    ln -s "$work/plugin/skills/meeting" "$work/linked/skills/meeting"

    local code=0
    PATH="$work/stub-version:$PATH" timeout 5 bash "$work/linked/skills/meeting/scripts/check-app-version" \
        > /dev/null 2>&1 || code=$?
    [ "$code" -eq 4 ] || { echo "код: $code"; return 1; }
}

start_WhenAppOlderThanPlugin_RefusesBeforeWindow() {
    plugin_copy 0.2.5
    stub_start
    stub_app_version "$work/stub-start" 0.2.4

    local code=0
    PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=5 \
        timeout 15 bash "$work/plugin/skills/meeting/scripts/meeting-start" 'x' > /dev/null 2> "$work/start.err" || code=$?
    [ "$code" -eq 4 ] || { echo "код: $code"; cat "$work/start.err"; return 1; }
    [ ! -f "$work/start.args" ] || { echo "окно открыто"; return 1; }
}

start_WhenOlderAppAllowed_OpensWindow() {
    new_meeting
    plugin_copy 0.2.5
    stub_start
    stub_app_version "$work/stub-start" 0.2.4
    current_json "$work/start.next" new "$meeting"

    local got
    got=$(PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=5 MEETING_ANY_APP_VERSION=1 \
        timeout 15 bash "$work/plugin/skills/meeting/scripts/meeting-start" 'x') || return 1
    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
}

refine_WhenAppOlderThanPlugin_RefusesBeforeWindow() {
    new_meeting
    end_of_recording 0
    plugin_copy 0.2.5
    stub_refine
    stub_app_version "$work/stub-refine" 0.2.4

    local code=0
    PATH="$work/stub-refine:$PATH" timeout 5 bash "$work/plugin/skills/meeting/scripts/meeting-refine" "$meeting" \
        > /dev/null 2> "$work/refine.err" || code=$?
    [ "$code" -eq 4 ] || { echo "код: $code"; cat "$work/refine.err"; return 1; }
    [ ! -f "$work/refine.args" ] || { echo "окно открыто"; return 1; }
}

# Заглушка powershell.exe для meeting-install: пишет адрес релизов и команду, выходит с кодом из setup.code.
stub_setup() {
    rm -rf "$work/stub-setup"
    mkdir -p "$work/stub-setup"
    cat > "$work/stub-setup/powershell.exe" <<EOF
#!/usr/bin/env bash
printf '%s\n' "\$MEETING_RELEASES" > "$work/setup.releases"
printf '%s\n' "\$WSLENV" > "$work/setup.wslenv"
printf '%s\n' "\$*" > "$work/setup.command"
exit \$(cat "$work/setup.code")
EOF
    chmod +x "$work/stub-setup/powershell.exe"
}

setup_WhenRun_RunsReleaseInstallerAndPassesItsExitCode() {
    stub_setup
    echo 7 > "$work/setup.code"

    local code=0
    PATH="$work/stub-setup:$PATH" bash "$bin/meeting-install" > /dev/null 2>&1 || code=$?

    [ "$code" -eq 7 ] || { echo "код: $code"; return 1; }
    [ "$(cat "$work/setup.releases")" = 'https://github.com/juk-777/MeetingAssistant/releases' ] ||
        { cat "$work/setup.releases"; return 1; }
    grep -q 'latest/download/install.ps1' "$work/setup.command" && grep -q -- '-File' "$work/setup.command" &&
        grep -q -- '-ReleaseBase \$releases' "$work/setup.command" || { cat "$work/setup.command"; return 1; }
}

setup_WhenRunFromWsl_PassesReleasesToWindows() {
    stub_setup
    echo 0 > "$work/setup.code"

    PATH="$work/stub-setup:$PATH" WSLENV="USERPROFILE/p" bash "$bin/meeting-install" > /dev/null 2>&1 || return 1

    [[ ":$(cat "$work/setup.wslenv"):" == *:MEETING_RELEASES:* ]] || { cat "$work/setup.wslenv"; return 1; }
}

setup_WhenReleasesGiven_UsesThem() {
    stub_setup
    echo 0 > "$work/setup.code"

    PATH="$work/stub-setup:$PATH" MEETING_RELEASES='D:\releases' bash "$bin/meeting-install" > /dev/null 2>&1 || return 1

    [ "$(cat "$work/setup.releases")" = 'D:\releases' ] || { cat "$work/setup.releases"; return 1; }
}

start_WhenNameBreaksWindowsCommandLine_RefusesWithoutStarting() {
    stub_start
    local name
    for name in 'a"b' 'a%PATH%b' 'a\'; do
        if PATH="$work/stub-start:$PATH" MEETINGS_ROOT="$work/start-root" bash "$bin/meeting-start" "$name" 2> /dev/null; then
            echo "отказа нет: $name"
            return 1
        fi
        [ ! -f "$work/start.args" ] || { echo "запуск был: $name"; return 1; }
    done
}

# expect_hint <ожидаемый текст>: в hints.md ровно одна строка, поля события сохранены, время записи — epoch.
expect_hint() {
    local rows at written number text
    rows=$(wc -l < "$meeting/hints.md")
    [ "$rows" -eq 1 ] || { echo "строк: $rows"; cat "$meeting/hints.md"; return 1; }
    IFS=$'\t' read -r at written number text < "$meeting/hints.md"
    [ "$at" = "1762774262.007" ] && [ "$number" = "7" ] || { echo "событие: $at, строка: $number"; return 1; }
    [[ $written =~ ^[0-9]+\.[0-9]{3}$ ]] || { echo "время записи: $written"; return 1; }
    [ "$text" = "$1" ] || { echo "текст: $text"; return 1; }
}

hint_WhenMultiline_WritesOneRowJoinedWithSlash() {
    new_meeting

    bash "$bin/meeting-hint" "$meeting" 1762774262.007 7 $'Суть подсказки\n\nИсточник: docs/x.md:12\n' || return 1

    expect_hint "Суть подсказки / Источник: docs/x.md:12"
}

hint_WhenTabsInText_ReplacesThemWithSpace() {
    new_meeting

    bash "$bin/meeting-hint" "$meeting" 1762774262.007 7 $'колонка\tвторая' || return 1

    expect_hint "колонка вторая"
}

hint_WhenCarriageReturns_DropsThem() {
    new_meeting

    bash "$bin/meeting-hint" "$meeting" 1762774262.007 7 $'первая\r\nвторая\r' || return 1

    expect_hint "первая / вторая"
}

hint_WhenSilence_WritesDash() {
    new_meeting

    bash "$bin/meeting-hint" "$meeting" 1762774262.007 7 "" || return 1

    expect_hint "-"
}

# Заглушка powershell.exe: записывает, с каким текстом и WSLENV её вызвали, — как его увидит Windows-процесс.
stub_powershell() {
    mkdir -p "$work/stub-ps"
    printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$MEETING_NOTIFY_TEXT" > "%s/notify.text"\nprintf "%%s\\n" "$WSLENV" > "%s/notify.wslenv"\n' \
        "$work" "$work" > "$work/stub-ps/powershell.exe"
    chmod +x "$work/stub-ps/powershell.exe"
    rm -f "$work/notify.text" "$work/notify.wslenv"
}

# notify_meeting: каталог встречи с включёнными уведомлениями (отметка notify).
notify_meeting() {
    new_meeting
    touch "$meeting/notify"
}

notify_WhenPowershellPresent_PassesTextThroughWslenv() {
    notify_meeting
    stub_powershell
    local text='Ответ: '\''да'\'' "нет" $HOME `x`'

    PATH="$work/stub-ps:$PATH" WSLENV="USERPROFILE/p" bash "$bin/meeting-notify" "$meeting" "$text"$'\r' || return 1

    [ "$(cat "$work/notify.text")" = "$text" ] || { echo "текст: $(cat "$work/notify.text")"; return 1; }
    [ "$(cat "$work/notify.wslenv")" = "USERPROFILE/p:MEETING_NOTIFY_TEXT" ] ||
        { echo "WSLENV: $(cat "$work/notify.wslenv")"; return 1; }
}

notify_WhenMultiline_JoinsLinesWithSpace() {
    notify_meeting
    stub_powershell

    PATH="$work/stub-ps:$PATH" bash "$bin/meeting-notify" "$meeting" $'первая\r\nвторая' || return 1

    [ "$(cat "$work/notify.text")" = "первая вторая" ] || { echo "текст: $(cat "$work/notify.text")"; return 1; }
}

notify_WhenNoWslenvBefore_SetsOnlyItsName() {
    notify_meeting
    stub_powershell

    PATH="$work/stub-ps:$PATH" WSLENV= bash "$bin/meeting-notify" "$meeting" "текст" || return 1

    [ "$(cat "$work/notify.wslenv")" = "MEETING_NOTIFY_TEXT" ] || { echo "WSLENV: $(cat "$work/notify.wslenv")"; return 1; }
}

# stub_native <каталог> <переменная>: заглушка powershell.exe отдаёт переменную настоящему процессу Windows
# (cmd.exe) и пишет, что тот увидел, в native.out. Git Bash переделывает похожие на путь значения переменных,
# когда запускает программу Windows, — заглушка-скрипт этого не видит, cmd.exe видит.
stub_native() {
    mkdir -p "$1"
    rm -f "$work/native.out"
    printf '#!/usr/bin/env bash\ncmd.exe //c "echo %%%s%%" | tr -d "\\r" > "%s/native.out"\n' "$2" "$work" > "$1/powershell.exe"
    chmod +x "$1/powershell.exe"
}

notify_WhenTextStartsWithSlashInGitBash_ReachesWindowsUnchanged() {
    notify_meeting
    stub_native "$work/stub-native" MEETING_NOTIFY_TEXT

    PATH="$work/stub-native:$PATH" bash "$bin/meeting-notify" "$meeting" '/api/orders 500' || return 1

    [ "$(cat "$work/native.out")" = '/api/orders 500' ] || { cat "$work/native.out"; return 1; }
}

start_WhenNameStartsWithSlashInGitBash_ReachesWindowsUnchanged() {
    stub_native "$work/stub-native" MEETING_START_NAME
    mkdir -p "$work/start-root"

    PATH="$work/stub-native:$PATH" MEETINGS_ROOT="$work/start-root" MEETING_START_TIMEOUT=1 \
        timeout 15 bash "$bin/meeting-start" '/retro' > /dev/null 2>&1

    [ "$(cat "$work/native.out")" = '/retro' ] || { cat "$work/native.out"; return 1; }
}

notify_WhenNoPowershell_ExitsQuietly() {
    notify_meeting
    mkdir -p "$work/no-ps"
    local output

    output=$(PATH="$work/no-ps" /bin/bash "$bin/meeting-notify" "$meeting" "текст" 2>&1) || { echo "отказ: $output"; return 1; }

    [ -z "$output" ] || { echo "вывод: $output"; return 1; }
}

notify_WhenMeetingHasNoMark_ShowsNothing() {
    new_meeting
    stub_powershell
    local output

    output=$(PATH="$work/stub-ps:$PATH" bash "$bin/meeting-notify" "$meeting" "текст" 2>&1) ||
        { echo "отказ: $output"; return 1; }

    [ -z "$output" ] || { echo "вывод: $output"; return 1; }
    [ ! -e "$work/notify.text" ] || { echo "уведомление: $(cat "$work/notify.text")"; return 1; }
}

notify_WhenNoMeetingDirectory_RefusesWithUsage() {
    stub_powershell
    local code=0

    PATH="$work/stub-ps:$PATH" bash "$bin/meeting-notify" "текст" > /dev/null 2> "$work/notify.err" || code=$?
    [ "$code" -eq 2 ] || { echo "код без каталога: $code"; return 1; }
    code=0
    PATH="$work/stub-ps:$PATH" bash "$bin/meeting-notify" "$work/нет-встречи" "текст" > /dev/null 2>> "$work/notify.err" ||
        code=$?
    [ "$code" -eq 2 ] || { echo "код с несуществующим каталогом: $code"; return 1; }
    [ ! -e "$work/notify.text" ] || { echo "уведомление: $(cat "$work/notify.text")"; return 1; }
    grep -qF 'meeting-notify <каталог встречи> <текст>' "$work/notify.err" || { cat "$work/notify.err"; return 1; }
}

repo="$(cd "$(dirname "$0")/../.." && pwd)"
install="$repo/scripts/install-skill.sh"
skill_dir="$(cd "$repo/plugins/meeting/skills/meeting" && pwd -P)"

# Установка — в свой каталог настроек Claude Code, чтобы не тронуть настоящий.
install_into() {
    CLAUDE_CONFIG_DIR="$1" "$install" > "$work/install.log" 2>&1
}

install_WhenEmpty_LinksSkillAndRepeatIsNoOp() {
    local config="$work/config-empty"

    install_into "$config" || { cat "$work/install.log"; return 1; }
    install_into "$config" || { cat "$work/install.log"; return 1; }

    [ -L "$config/skills/meeting" ] || { echo "ссылки нет"; return 1; }
    [ "$(readlink -f "$config/skills/meeting")" = "$skill_dir" ] || { readlink -f "$config/skills/meeting"; return 1; }
}

install_WhenRepositoryOpenedThroughLink_RepeatIsNoOp() {
    local config="$work/config-linked"
    ln -s "$repo" "$work/repo-link"

    CLAUDE_CONFIG_DIR="$config" "$work/repo-link/scripts/install-skill.sh" > "$work/install.log" 2>&1 ||
        { cat "$work/install.log"; return 1; }
    CLAUDE_CONFIG_DIR="$config" "$work/repo-link/scripts/install-skill.sh" > "$work/install.log" 2>&1 ||
        { cat "$work/install.log"; return 1; }
}

install_WhenTargetIsDirectory_RefusesAndKeepsIt() {
    local config="$work/config-taken"
    mkdir -p "$config/skills/meeting"
    touch "$config/skills/meeting/own.md"

    if install_into "$config"; then
        echo "отказа нет"
        return 1
    fi
    [ -f "$config/skills/meeting/own.md" ] && [ ! -L "$config/skills/meeting" ] || { echo "каталог тронут"; return 1; }
}

install_WhenLinkedElsewhere_RefusesAndKeepsLink() {
    local config="$work/config-other"
    mkdir -p "$config/skills" "$work/other-skill"
    ln -s "$work/other-skill" "$config/skills/meeting"

    if install_into "$config"; then
        echo "отказа нет"
        return 1
    fi
    [ "$(readlink -f "$config/skills/meeting")" = "$work/other-skill" ] || { echo "ссылка тронута"; return 1; }
}

# Скрипты выпуска и моделей репозитория — те же bash-тесты: отдельного набора ради нескольких скриптов нет.
# grep -P отказывает без локали UTF-8, а неинтерактивный Git Bash её не задаёт.
models_WhenChecksumsListedInSeveralScripts_TheyMatch() {
    local -x LC_ALL=C.UTF-8
    local name ps sh linux
    for name in vad recognizer; do
        ps=$(grep -oP "^\\\$${name}Sha256 = '\K[0-9a-f]{64}" "$repo/scripts/install.ps1")
        sh=$(grep -oP "^${name}_sha256=\K[0-9a-f]{64}" "$repo/scripts/download-models.sh")
        linux=$(grep -oP "^${name}_sha256=\K[0-9a-f]{64}" "$repo/scripts/install.sh")
        [ -n "$ps" ] && [ "$ps" = "$sh" ] && [ "$ps" = "$linux" ] ||
            { echo "$name: install.ps1 '$ps', download-models.sh '$sh', install.sh '$linux'"; return 1; }
    done
    ps=$(grep -oP "^\\\$whisperSha256 = '\K[0-9a-f]{64}" "$repo/scripts/install.ps1")
    linux=$(grep -oP "^whisper_sha256=\K[0-9a-f]{64}" "$repo/scripts/install.sh")
    [ -n "$ps" ] && [ "$ps" = "$linux" ] || { echo "whisper: install.ps1 '$ps', install.sh '$linux'"; return 1; }
}

models_WhenWhisperFileNamedInSeveralPlaces_NamesMatch() {
    local -x LC_ALL=C.UTF-8
    local code ps linux refine
    code=$(grep -oP 'WhisperFile = "\K[^"]+' "$repo/src/MeetingAssistant.Infrastructure/Speech/SpeechOptions.cs")
    ps=$(grep -oP "^\\\$whisperFile = '\K[^']+" "$repo/scripts/install.ps1")
    linux=$(grep -oP '^whisper_file=\K\S+' "$repo/scripts/install.sh")
    refine=$(grep -oP '^whisper_file=\K\S+' "$repo/plugins/meeting/skills/meeting/scripts/meeting-refine")
    [ -n "$code" ] && [ "$code" = "$ps" ] && [ "$code" = "$linux" ] && [ "$code" = "$refine" ] ||
        { echo "SpeechModels '$code', install.ps1 '$ps', install.sh '$linux', meeting-refine '$refine'"; return 1; }
}

# Приложение проверяет на старте те файлы модели, которые знает SpeechModels, а ставят их install.ps1, install.sh
# и download-models.sh (CI берёт модели последним): расхождение со скриптами установки тесты C# не видят.
models_WhenRecognizerNamedInSeveralPlaces_NamesMatch() {
    local -x LC_ALL=C.UTF-8
    local options="$repo/src/MeetingAssistant.Infrastructure/Speech/SpeechOptions.cs"
    local code ps sh linux code_files ps_files sh_files linux_files
    code=$(grep -oP 'RecognizerDirectory = "\K[^"]+' "$options")
    ps=$(grep -oP "^\\\$recognizerDirectory = '\K[^']+" "$repo/scripts/install.ps1")
    sh=$(grep -oP '^recognizer=\K\S+' "$repo/scripts/download-models.sh")
    linux=$(grep -oP '^recognizer=\K\S+' "$repo/scripts/install.sh")
    code_files=$(grep -oP 'Recognizer\w+File = "\K[^"]+' "$options" | sort | paste -sd' ')
    ps_files=$(grep '^\$modelFiles = ' "$repo/scripts/install.ps1" | grep -oP '\\\K[^"\\]+(?=")' | sort | paste -sd' ')
    sh_files=$(grep -oP '"\$recognizer/\K[^"]+' "$repo/scripts/download-models.sh" | sort -u | paste -sd' ')
    linux_files=$(grep '^model_files=' "$repo/scripts/install.sh" | grep -oP '"\$recognizer/\K[^"]+' | sort | paste -sd' ')
    [ -n "$code" ] && [ "$code" = "$ps" ] && [ "$code" = "$sh" ] && [ "$code" = "$linux" ] ||
        { echo "каталог: SpeechModels '$code', install.ps1 '$ps', download-models.sh '$sh', install.sh '$linux'"; return 1; }
    [ -n "$code_files" ] && [ "$code_files" = "$ps_files" ] && [ "$code_files" = "$sh_files" ] &&
        [ "$code_files" = "$linux_files" ] ||
        { echo "файлы: SpeechModels '$code_files', install.ps1 '$ps_files', download-models.sh '$sh_files'," \
            "install.sh '$linux_files'"; return 1; }
}

# install.sh — на подменённом домашнем каталоге и релизе в каталоге. Модели уже стоят: установка их не качает.
linuxsetup_home() {
    home=$(mktemp -d "$work/home.XXXX")
    local -x LC_ALL=C.UTF-8
    local models="$home/.local/share/meeting-assistant/models" recognizer
    recognizer=$(grep -oP '^recognizer=\K\S+' "$repo/scripts/install.sh")
    mkdir -p "$models/$recognizer"
    touch "$models/silero_vad.onnx" "$models/$recognizer/model.int8.onnx" "$models/$recognizer/tokens.txt" \
        "$models/$(grep -oP '^whisper_file=\K\S+' "$repo/scripts/install.sh")"
}

# linuxsetup_release <версия> [тело заглушки] [без окна]: архив с заглушками meeting и meeting-window и его сумма. Без
# тела заглушка meeting на любой вызов печатает версию; третий аргумент — архив без окна записи.
linuxsetup_release() {
    local stage="$work/release-stage"
    rm -rf "$stage" "$work/release" && mkdir -p "$stage" "$work/release"
    printf '#!/usr/bin/env bash\n%s\n' "${2:-echo $1}" > "$stage/meeting"
    chmod +x "$stage/meeting"
    if [ -z "${3:-}" ]; then
        printf '#!/usr/bin/env bash\nexit 0\n' > "$stage/meeting-window"
        chmod +x "$stage/meeting-window"
    fi
    tar -czf "$work/release/meeting-linux-x64.tar.gz" -C "$stage" .
    (cd "$work/release" && sha256sum meeting-linux-x64.tar.gz > meeting-linux-x64.tar.gz.sha256)
}

linuxsetup_run() {
    env -u XDG_DATA_HOME -u Storage__MeetingsRoot HOME="$home" \
        bash "$repo/scripts/install.sh" --release-base "$work/release" "$@" > "$work/setup.log" 2>&1
}

# linuxsetup_profile <переменная>: значение после входа в систему — ~/.profile, прочитанный чистой оболочкой.
linuxsetup_profile() {
    env -i HOME="$home" PATH=/usr/bin:/bin bash -c '. "$HOME/.profile"; printf "%s" "${!1}"' _ "$1"
}

linuxsetup_WhenReleaseInDirectory_InstallsAppLinkAndProfileVariables() {
    linuxsetup_home
    linuxsetup_release 1.0.0
    printf 'строка пользователя\n' > "$home/.profile"
    linuxsetup_run || { cat "$work/setup.log"; return 1; }
    [ "$(env -i HOME="$home" PATH="$(linuxsetup_profile PATH)" bash -c 'meeting --version')" = 1.0.0 ] ||
        { echo "meeting по PATH из ~/.profile не отвечает версией"; return 1; }
    [ "$(linuxsetup_profile Storage__MeetingsRoot)" = "$home/Meetings" ] && [ -d "$home/Meetings" ] ||
        { echo "корень встреч: '$(linuxsetup_profile Storage__MeetingsRoot)'"; return 1; }
    [ "$(linuxsetup_profile Speech__ModelsDirectory)" = "$home/.local/share/meeting-assistant/models" ] ||
        { echo "модели: '$(linuxsetup_profile Speech__ModelsDirectory)'"; return 1; }
    [ "$(head -1 "$home/.profile")" = 'строка пользователя' ] || { echo "строка пользователя потеряна"; return 1; }
}

linuxsetup_WhenRepeatedWithNewRelease_ReplacesAppKeepsRootAndOneBlock() {
    linuxsetup_home
    linuxsetup_release 1.0.0
    linuxsetup_run --meetings-root "$work/встречи с пробелом" || { cat "$work/setup.log"; return 1; }
    linuxsetup_release 2.0.0
    linuxsetup_run || { cat "$work/setup.log"; return 1; }
    [ "$("$home/.local/bin/meeting" --version)" = 2.0.0 ] || { echo "app не заменён"; return 1; }
    [ "$(linuxsetup_profile Storage__MeetingsRoot)" = "$work/встречи с пробелом" ] ||
        { echo "корень встреч: '$(linuxsetup_profile Storage__MeetingsRoot)'"; return 1; }
    [ "$(grep -c '^# >>> meeting-assistant >>>$' "$home/.profile")" = 1 ] || { cat "$home/.profile"; return 1; }
}

linuxsetup_WhenReleaseHasNoWindow_RefusesAndKeepsInstalledApp() {
    linuxsetup_home
    linuxsetup_release 1.0.0
    linuxsetup_run || { cat "$work/setup.log"; return 1; }
    linuxsetup_release 2.0.0 '' без-окна
    if linuxsetup_run; then
        echo "отказа нет"
        return 1
    fi
    grep -q 'нет исполняемого meeting-window' "$work/setup.log" || { cat "$work/setup.log"; return 1; }
    [ "$("$home/.local/share/meeting-assistant/app/meeting")" = 1.0.0 ] || { echo "app заменён"; return 1; }
}

linuxsetup_WhenArchiveChecksumWrong_RefusesAndKeepsInstalledApp() {
    linuxsetup_home
    linuxsetup_release 1.0.0
    linuxsetup_run || { cat "$work/setup.log"; return 1; }
    linuxsetup_release 2.0.0
    printf '%064d  meeting-linux-x64.tar.gz\n' 0 > "$work/release/meeting-linux-x64.tar.gz.sha256"
    if linuxsetup_run; then
        echo "отказа нет"
        return 1
    fi
    grep -q 'Контрольная сумма' "$work/setup.log" || { cat "$work/setup.log"; return 1; }
    [ "$("$home/.local/bin/meeting" --version)" = 1.0.0 ] || { echo "установленный app тронут"; return 1; }
}

linuxsetup_WhenForeignFileHoldsLinkName_RefusesAndKeepsIt() {
    linuxsetup_home
    linuxsetup_release 1.0.0
    mkdir -p "$home/.local/bin"
    printf 'чужой\n' > "$home/.local/bin/meeting"
    if linuxsetup_run; then
        echo "отказа нет"
        return 1
    fi
    [ "$(cat "$home/.local/bin/meeting")" = 'чужой' ] || { echo "чужой файл тронут"; return 1; }
}

linuxsetup_WhenForeignLinkHoldsLinkName_RefusesAndKeepsIt() {
    linuxsetup_home
    linuxsetup_release 1.0.0
    mkdir -p "$home/.local/bin"
    ln -s "$work/своя-сборка" "$home/.local/bin/meeting"
    if linuxsetup_run; then
        echo "отказа нет"
        return 1
    fi
    [ "$(readlink "$home/.local/bin/meeting")" = "$work/своя-сборка" ] || { echo "чужая ссылка тронута"; return 1; }
    [ ! -e "$home/.local/share/meeting-assistant/app" ] || { echo "app поставлен до отказа"; return 1; }
}

linuxsetup_WhenProfileBlockHasNoEnd_RefusesAndKeepsProfile() {
    linuxsetup_home
    linuxsetup_release 1.0.0
    printf 'до\n# >>> meeting-assistant >>>\nexport X=1\nстрока пользователя\n' > "$home/.profile"
    cp "$home/.profile" "$work/profile.before"
    if linuxsetup_run; then
        echo "отказа нет"
        return 1
    fi
    cmp -s "$home/.profile" "$work/profile.before" || { echo "~/.profile тронут"; return 1; }
}

# Корень с кириллицей и кавычкой, установка в локали C: значение читает и sh (dash), не только bash.
linuxsetup_WhenRootNotAsciiInCLocale_ShReadsIt() {
    linuxsetup_home
    linuxsetup_release 1.0.0
    local root="$work/встречи 'и кавычка'" got
    LC_ALL=C linuxsetup_run --meetings-root "$root" || { cat "$work/setup.log"; return 1; }
    got=$(env -i HOME="$home" sh -c '. "$HOME/.profile"; printf "%s" "$Storage__MeetingsRoot"')
    [ "$got" = "$root" ] || { echo "sh прочёл: '$got'"; return 1; }
}

# Модели не стоят и качаются из каталога-подмены: файл с неверной суммой не ставится, app не тронут.
linuxsetup_WhenModelChecksumWrong_RefusesBeforeApp() {
    home=$(mktemp -d "$work/home.XXXX")
    linuxsetup_release 1.0.0
    mkdir -p "$work/model-release"
    printf 'не модель\n' > "$work/model-release/silero_vad.onnx"
    if MEETING_MODEL_RELEASE="$work/model-release" linuxsetup_run; then
        echo "отказа нет"
        return 1
    fi
    grep -q 'Контрольная сумма silero_vad.onnx' "$work/setup.log" || { cat "$work/setup.log"; return 1; }
    [ ! -e "$home/.local/share/meeting-assistant/app" ] || { echo "app поставлен"; return 1; }
}

linuxsetup_WhenWhisperChecksumWrong_RefusesAndDoesNotPlaceIt() {
    linuxsetup_home
    linuxsetup_release 1.0.0
    local whisper
    whisper=$(grep -oP '^whisper_file=\K\S+' "$repo/scripts/install.sh")
    rm "$home/.local/share/meeting-assistant/models/$whisper"
    mkdir -p "$work/whisper-source"
    printf 'не модель\n' > "$work/whisper-source/$whisper"
    if MEETING_WHISPER_SOURCE="$work/whisper-source" linuxsetup_run; then
        echo "отказа нет"
        return 1
    fi
    grep -q "Контрольная сумма $whisper" "$work/setup.log" || { cat "$work/setup.log"; return 1; }
    [ ! -e "$home/.local/share/meeting-assistant/models/$whisper" ] || { echo "Whisper поставлен"; return 1; }
}

# Скилл на Linux. PATH — каталог ссылок на программы машины без powershell.exe, эмуляторов терминала и notify-send
# (WSL видит Windows, у разработчика на Linux есть настоящий терминал), впереди — заглушки теста.
linux_bin() {
    [ ! -d "$work/linux-bin" ] || return 0
    mkdir -p "$work/linux-bin"
    local dir file name
    local IFS=:
    for dir in $PATH; do
        [[ $dir != /mnt/* ]] || continue
        for file in "$dir"/*; do
            name=${file##*/}
            case $name in
                powershell.exe | x-terminal-emulator | gnome-terminal | konsole | xfce4-terminal | xterm | notify-send) continue ;;
            esac
            if [ -x "$file" ] && [ ! -d "$file" ] && [ ! -e "$work/linux-bin/$name" ]; then
                ln -s "$file" "$work/linux-bin/$name"
            fi
        done
    done
}

# linux_skill <каталог заглушек> <скрипт или путь> <аргументы…>: скрипт скилла как на Linux, домашний каталог — $home.
linux_skill() {
    local stubs=$1 script=$2
    shift 2
    [[ $script == */* ]] || script="$bin/$script"
    linux_bin
    mkdir -p "$stubs"
    env -u XDG_DATA_HOME -u Storage__MeetingsRoot -u Speech__ModelsDirectory -u Speech__RefineThreads -u MEETINGS_ROOT \
        -u WSL_DISTRO_NAME ${LINUX_SKILL_ENV:-} HOME="$home" PATH="$stubs:$work/linux-bin" bash "$script" "$@"
}

# linux_installed: install.sh ставит в $home заглушку meeting. На --version она отвечает 9.9.9, на остальное пишет
# аргументы и настройки в linux-meeting.* и кладёт приготовленный start.next как current.json корня встреч.
linux_installed() {
    linuxsetup_home
    linuxsetup_release 9.9.9 "$(cat <<EOF
[ "\$1" != --version ] || { echo 9.9.9; exit 0; }
printf '%s\n' "\$@" > "$work/linux-meeting.args"
printf '%s\n%s\n%s\n' "\$Storage__MeetingsRoot" "\$Speech__ModelsDirectory" "\${Speech__RefineThreads:-}" > "$work/linux-meeting.env"
[ ! -f "$work/start.next" ] || cp "$work/start.next" "\$Storage__MeetingsRoot/current.json"
EOF
)"
    rm -rf "$work/linux-meeting.args" "$work/linux-meeting.env" "$work/start.next" "$work/linux-root" \
        "$work/terminal.used" "$work/stub-term" "$work/linux-window.args" "$work/start.closed" "$work/window.fail"
    linuxsetup_run --meetings-root "$work/linux-root" || { cat "$work/setup.log"; return 1; }
    linux_window_stub
}

# linux_window_stub: заглушка окна записи рядом с установленным meeting. Пишет аргументы в linux-window.args и
# настройки в linux-meeting.env; приготовленный start.next кладёт как current.json корня с отметкой session из
# --session в каталоге встречи, как «Начать запись»; при
# start.closed кладёт window-closed с меткой из --session, как окно, закрытое без старта; при window.fail отказывает,
# как без дисплея.
linux_window_stub() {
    local window="$home/.local/share/meeting-assistant/app/meeting-window"
    cat > "$window" <<EOF
#!/usr/bin/env bash
printf '%s\n' "\$@" > "$work/linux-window.args"
printf '%s\n%s\n%s\n' "\$Storage__MeetingsRoot" "\$Speech__ModelsDirectory" "\${Speech__RefineThreads:-}" > "$work/linux-meeting.env"
[ ! -f "$work/window.fail" ] || { echo 'Нет графического дисплея' >&2; exit 2; }
session=""
previous=""
for argument in "\$@"; do
    [ "\$previous" != --session ] || session=\$argument
    previous=\$argument
done
if [ -f "$work/start.next" ]; then
    printf '%s' "\$session" > "\$(bash "$bin/current-field" "$work/start.next" directory)/session"
    cp "$work/start.next" "\$Storage__MeetingsRoot/current.json"
fi
[ ! -f "$work/start.closed" ] || printf '%s' "\$session" > "\$Storage__MeetingsRoot/window-closed"
EOF
    chmod +x "$window"
}

# stub_terminal <каталог> <эмулятор> [ключ]: принимает команду после своего ключа (без ключа — сразу) и исполняет
# её, как окно. Чужой ключ — отказ на старте, как у настоящего эмулятора.
stub_terminal() {
    mkdir -p "$1"
    cat > "$1/$2" <<EOF
#!/usr/bin/env bash
if [ -n '${3:-}' ]; then
    [ "\$1" = '${3:-}' ] || { echo "ключ \$1 вместо ${3:-}" >&2; exit 9; }
    shift
fi
echo '$2' > "$work/terminal.used"
"\$@"
EOF
    chmod +x "$1/$2"
}

linuxdir_WhenInstalledByInstallSh_FindsItsRootModelsAndApp() {
    linux_installed || return 1
    local got
    got=$(linux_skill "$work/stub-none" meeting-dir --root) || return 1
    [ "$got" = "$work/linux-root" ] || { echo "корень: $got"; return 1; }
    got=$(linux_skill "$work/stub-none" linux-setting models) || return 1
    [ "$got" = "$home/.local/share/meeting-assistant/models" ] || { echo "модели: $got"; return 1; }
    got=$(linux_skill "$work/stub-none" linux-setting app) || return 1
    [ "$("$got" --version)" = 9.9.9 ] || { echo "meeting: $got"; return 1; }
}

linuxdir_WhenProfileHasNoBlock_TakesEnvironment() {
    home=$(mktemp -d "$work/home.XXXX")
    linux_bin
    local got
    got=$(env -u MEETINGS_ROOT -u WSL_DISTRO_NAME HOME="$home" PATH="$work/linux-bin" Storage__MeetingsRoot="$work/env-root" \
        bash "$bin/meeting-dir" --root) || return 1
    [ "$got" = "$work/env-root" ] || { echo "корень: $got"; return 1; }
}

linuxdir_WhenNothingInstalled_ExitsAsNotInstalled() {
    home=$(mktemp -d "$work/home.XXXX")
    local code=0
    linux_skill "$work/stub-none" meeting-dir --root > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
}

linuxstart_WhenNewMeetingAppears_PassesNameAsIsAndPrintsIt() {
    linux_installed || return 1
    new_meeting
    current_json "$work/start.next" new "$meeting"
    printf 'термин\n' > "$work/словарь.txt"
    local name='Встреча "с" $HOME и `id`' got
    got=$(cd "$work" && MEETING_START_TIMEOUT=5 linux_skill "$work/stub-none" meeting-start "$name" 'словарь.txt') ||
        return 1
    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
    [ "$(sed 4d "$work/linux-window.args")" = "$(printf '%s\n' --name "$name" --session --glossary "$work/словарь.txt")" ] ||
        { cat "$work/linux-window.args"; return 1; }
    [[ $(sed -n 4p "$work/linux-window.args") =~ ^[0-9a-f]{16}$ ]] || { echo "метка:"; cat "$work/linux-window.args"; return 1; }
    [ "$(cat "$work/linux-meeting.env")" = "$(printf '%s\n' "$work/linux-root" "$home/.local/share/meeting-assistant/models" '')" ] ||
        { cat "$work/linux-meeting.env"; return 1; }
}

linuxstart_WhenScreenGiven_PassesItToWindow() {
    linux_installed || return 1
    new_meeting
    current_json "$work/start.next" new "$meeting"
    MEETING_START_TIMEOUT=5 linux_skill "$work/stub-none" meeting-start 'x' --screen > /dev/null || return 1
    [ "$(sed 4d "$work/linux-window.args")" = "$(printf '%s\n' --name x --session --screen)" ] ||
        { cat "$work/linux-window.args"; return 1; }
}

linuxstart_WhenWindowClosedWithoutStart_ExitsWithCode5() {
    linux_installed || return 1
    touch "$work/start.closed"
    local code=0 started=$SECONDS
    MEETING_START_TIMEOUT=30 linux_skill "$work/stub-none" meeting-start 'x' > /dev/null 2>&1 || code=$?
    [ "$code" -eq 5 ] || { echo "код: $code"; return 1; }
    [ $((SECONDS - started)) -lt 10 ] || { echo "ждал срок"; return 1; }
}

linuxstart_WhenOtherWindowClosedMarkLeft_WaitsForMeetingAndKeepsMark() {
    linux_installed || return 1
    new_meeting
    current_json "$work/start.next" new "$meeting"
    mkdir -p "$work/linux-root"
    printf 'ffffffffffffffff' > "$work/linux-root/window-closed"
    local got
    got=$(MEETING_START_TIMEOUT=5 linux_skill "$work/stub-none" meeting-start 'x') || return 1
    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
    [ "$(cat "$work/linux-root/window-closed")" = ffffffffffffffff ] || { echo "отметка снята или изменена"; return 1; }
}

# Окно без дисплея выходит с отказом сразу: его строка доходит до сессии без ожидания срока.
linuxstart_WhenWindowFailsToOpen_RefusesWithItsReasonWithoutWaiting() {
    linux_installed || return 1
    touch "$work/window.fail"
    local started=$SECONDS code=0
    MEETING_START_TIMEOUT=30 linux_skill "$work/stub-none" meeting-start 'x' > /dev/null 2> "$work/start.err" || code=$?
    [ "$code" -eq 1 ] || { echo "код: $code"; cat "$work/start.err"; return 1; }
    [ $((SECONDS - started)) -lt 10 ] || { echo "ждал новую встречу"; return 1; }
    grep -q 'Нет графического дисплея' "$work/start.err" || { cat "$work/start.err"; return 1; }
}

linuxstart_WhenModelsNotSet_ExitsAsNotInstalledWithoutWindow() {
    linux_installed || return 1
    sed -i '/^export Speech__ModelsDirectory=/d' "$home/.profile"
    local code=0
    MEETING_START_TIMEOUT=2 linux_skill "$work/stub-none" meeting-start 'x' > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
    [ ! -f "$work/linux-window.args" ] || { echo "окно открыто"; return 1; }
}

linuxstart_WhenWindowNotInstalled_ExitsAsNotInstalled() {
    linux_installed || return 1
    rm "$home/.local/share/meeting-assistant/app/meeting-window"
    local code=0
    MEETING_START_TIMEOUT=2 linux_skill "$work/stub-none" meeting-start 'x' > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
}

# WSL без powershell.exe (interop выключен) — не Linux: запись там шла бы без системного звука Windows.
linuxwsl_WhenNoPowershell_RefusesInsteadOfLinuxPath() {
    linux_installed || return 1
    linux_bin
    local script code
    for script in meeting-start meeting-install meeting-dir; do
        code=0
        env -u MEETINGS_ROOT -u Storage__MeetingsRoot WSL_DISTRO_NAME=Ubuntu HOME="$home" \
            PATH="$work/linux-bin" MEETING_START_TIMEOUT=2 bash "$bin/$script" \
            $([ "$script" != meeting-start ] || echo x) > /dev/null 2> "$work/wsl.err" || code=$?
        [ "$code" -eq 1 ] && grep -q 'WSL без powershell.exe' "$work/wsl.err" ||
            { echo "$script: код $code"; cat "$work/wsl.err"; return 1; }
    done
    [ ! -f "$work/linux-window.args" ] || { echo "окно открыто"; return 1; }
}

linuxstart_WhenAppNotInstalled_ExitsAsNotInstalled() {
    linux_installed || return 1
    rm -rf "$home/.local/share/meeting-assistant/app"
    local code=0
    MEETING_START_TIMEOUT=2 linux_skill "$work/stub-none" meeting-start 'x' > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
}

# Окно уточнения — эмулятор терминала (linux-window, linux-terminal).
finished_linux_meeting() {
    new_meeting
    printf '1\t1762774261.000\tконец записи\n' > "$meeting/events.log"
}

linuxrefine_WhenOnlyOneTerminal_OpensItWithItsKey() {
    linux_installed || return 1
    finished_linux_meeting
    local pair terminal
    for pair in 'xdg-terminal-exec' 'ptyxis --' 'x-terminal-emulator -e' 'gnome-terminal --' 'konsole -e' \
        'xfce4-terminal -x' 'xterm -e'; do
        terminal=${pair%% *}
        rm -rf "$work/stub-term" "$work/terminal.used"
        if [ "$terminal" = "$pair" ]; then
            stub_terminal "$work/stub-term" "$terminal"
        else
            stub_terminal "$work/stub-term" "$terminal" "${pair#* }"
        fi
        linux_skill "$work/stub-term" meeting-refine "$meeting" > /dev/null 2> "$work/refine.err" ||
            { echo "$terminal:"; cat "$work/refine.err"; return 1; }
        [ "$(cat "$work/terminal.used")" = "$terminal" ] || { echo "$terminal: открыт $(cat "$work/terminal.used")"; return 1; }
    done
}

linuxrefine_WhenSeveralTerminals_TakesSystemChoiceFirst() {
    linux_installed || return 1
    finished_linux_meeting
    stub_terminal "$work/stub-term" gnome-terminal --
    stub_terminal "$work/stub-term" x-terminal-emulator -e
    stub_terminal "$work/stub-term" xdg-terminal-exec
    linux_skill "$work/stub-term" meeting-refine "$meeting" > /dev/null || return 1
    [ "$(cat "$work/terminal.used")" = xdg-terminal-exec ] || { cat "$work/terminal.used"; return 1; }
}

# Поставщик x-terminal-emulator без ключа -e (Ptyxis в Ubuntu 26.04) отказывает на старте: окно открывает следующий.
linuxrefine_WhenTerminalRefusesItsKey_OpensNextOne() {
    linux_installed || return 1
    finished_linux_meeting
    stub_terminal "$work/stub-term" x-terminal-emulator --
    stub_terminal "$work/stub-term" xterm -e
    linux_skill "$work/stub-term" meeting-refine "$meeting" > /dev/null 2> "$work/refine.err" ||
        { cat "$work/refine.err"; return 1; }
    [ "$(cat "$work/terminal.used")" = xterm ] || { cat "$work/terminal.used"; return 1; }
}

# xterm и konsole живут, пока открыто окно: вызов из сессии не ждёт конца уточнения.
linuxrefine_WhenTerminalLivesWithWindow_ReturnsWithoutWaitingForIt() {
    linux_installed || return 1
    finished_linux_meeting
    mkdir -p "$work/stub-term"
    printf '#!/usr/bin/env bash\nshift\n"$@"\nsleep 15\n' > "$work/stub-term/xterm"
    chmod +x "$work/stub-term/xterm"
    local started=$SECONDS got
    got=$(linux_skill "$work/stub-term" meeting-refine "$meeting") || return 1
    [ $((SECONDS - started)) -lt 10 ] || { echo "ждал эмулятор $((SECONDS - started)) с"; return 1; }
    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
}

linuxrefine_WhenNoTerminal_RefusesWithCommandToRun() {
    linux_installed || return 1
    finished_linux_meeting
    if linux_skill "$work/stub-none" meeting-refine "$meeting" > /dev/null 2> "$work/refine.err"; then
        echo "отказа нет"
        return 1
    fi
    grep -qF "$home/.local/share/meeting-assistant/app/meeting refine" "$work/refine.err" ||
        { cat "$work/refine.err"; return 1; }
    [ ! -f "$work/linux-meeting.args" ] || { echo "meeting запущен"; return 1; }
}

linuxrefine_WhenModelsNotSet_ExitsAsNotInstalledWithoutWindow() {
    linux_installed || return 1
    finished_linux_meeting
    sed -i '/^export Speech__ModelsDirectory=/d' "$home/.profile"
    stub_terminal "$work/stub-term" xterm -e
    local code=0
    linux_skill "$work/stub-term" meeting-refine "$meeting" > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
    [ ! -f "$work/terminal.used" ] || { echo "окно открыто"; return 1; }
}

linuxrefine_WhenAppNotInstalled_ExitsAsNotInstalledWithoutWindow() {
    linux_installed || return 1
    finished_linux_meeting
    rm "$home/.local/share/meeting-assistant/app/meeting"
    stub_terminal "$work/stub-term" xterm -e
    local code=0
    linux_skill "$work/stub-term" meeting-refine "$meeting" > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
    [ ! -f "$work/terminal.used" ] || { echo "окно открыто"; return 1; }
}

linuxrefine_WhenTerminalFailsToOpen_Refuses() {
    linux_installed || return 1
    finished_linux_meeting
    stub_terminal "$work/stub-term" x-terminal-emulator --не-тот-ключ
    if linux_skill "$work/stub-term" meeting-refine "$meeting" > /dev/null 2> "$work/refine.err"; then
        echo "отказа нет"
        return 1
    fi
    grep -q 'не открылось' "$work/refine.err" || { cat "$work/refine.err"; return 1; }
}

linuxrefine_WhenMeetingFinished_OpensWindowForItAndPrintsIt() {
    linux_installed || return 1
    new_meeting
    printf '1\t1762774261.000\tконец записи\n' > "$meeting/events.log"
    stub_terminal "$work/stub-term" x-terminal-emulator -e
    local got
    got=$(linux_skill "$work/stub-term" meeting-refine "$meeting") || return 1
    [ "$got" = "$meeting" ] || { echo "получено: $got"; return 1; }
    [ "$(cat "$work/linux-meeting.args")" = "$(printf '%s\n' refine "$meeting")" ] ||
        { cat "$work/linux-meeting.args"; return 1; }
    [ "$(cat "$work/linux-meeting.env")" = "$(printf '%s\n' "$work/linux-root" "$home/.local/share/meeting-assistant/models" '')" ] ||
        { cat "$work/linux-meeting.env"; return 1; }
}

# Эмулятор с сервером окон окружения сессии не наследует: потоки уточнения доходят до окна аргументом.
linuxrefine_WhenRefineThreadsInSession_PassesThemToWindow() {
    linux_installed || return 1
    new_meeting
    printf '1\t1762774261.000\tконец записи\n' > "$meeting/events.log"
    # Эмулятор, который окружения сессии не наследует: команду окна он исполняет без переменной.
    mkdir -p "$work/stub-term"
    printf '#!/usr/bin/env bash\n[ "$1" = -e ] && shift\nenv -u Speech__RefineThreads "$@"\n' \
        > "$work/stub-term/x-terminal-emulator"
    chmod +x "$work/stub-term/x-terminal-emulator"
    LINUX_SKILL_ENV=Speech__RefineThreads=6 linux_skill "$work/stub-term" meeting-refine "$meeting" > /dev/null ||
        return 1
    [ "$(sed -n 3p "$work/linux-meeting.env")" = 6 ] || { cat "$work/linux-meeting.env"; return 1; }
}

linuxrefine_WhenWhisperMissing_ExitsAsNotInstalledWithoutWindow() {
    linux_installed || return 1
    rm "$home/.local/share/meeting-assistant/models/$(grep -oP '^whisper_file=\K\S+' "$repo/scripts/install.sh")"
    new_meeting
    printf '1\t1762774261.000\tконец записи\n' > "$meeting/events.log"
    stub_terminal "$work/stub-term" x-terminal-emulator -e
    local code=0
    linux_skill "$work/stub-term" meeting-refine "$meeting" > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
    [ ! -f "$work/terminal.used" ] || { echo "окно открыто"; return 1; }
}

linuxappversion_WhenInstalledAppOlderThanPlugin_RefusesWithCode4() {
    linux_installed || return 1
    local plugin code
    for plugin in 10.0.0 9.9.9 1.0.0; do
        plugin_copy "$plugin"
        code=0
        linux_skill "$work/stub-none" "$work/plugin/skills/meeting/scripts/check-app-version" > /dev/null 2>&1 || code=$?
        if [ "$plugin" = 10.0.0 ]; then
            [ "$code" -eq 4 ] || { echo "$plugin: код $code"; return 1; }
        else
            [ "$code" -eq 0 ] || { echo "$plugin: код $code"; return 1; }
        fi
    done
}

linuxappversion_WhenAppNotInstalled_ExitsAsNotInstalled() {
    home=$(mktemp -d "$work/home.XXXX")
    plugin_copy 1.0.0
    local code=0
    linux_skill "$work/stub-none" "$work/plugin/skills/meeting/scripts/check-app-version" > /dev/null 2>&1 || code=$?
    [ "$code" -eq 3 ] || { echo "код: $code"; return 1; }
}

linuxinstall_WhenReleasesInDirectory_RunsTheirInstallSh() {
    linuxsetup_home
    linuxsetup_release 1.2.3
    cp "$repo/scripts/install.sh" "$work/release/"
    MEETING_RELEASES="$work/release" linux_skill "$work/stub-none" meeting-install > "$work/setup.log" 2>&1 ||
        { cat "$work/setup.log"; return 1; }
    [ "$("$home/.local/bin/meeting" --version)" = 1.2.3 ] || { echo "meeting не поставлен"; return 1; }
}

linuxnotify_WhenNotifySendPresent_PassesTitleAndJoinedText() {
    home=$(mktemp -d "$work/home.XXXX")
    mkdir -p "$work/stub-notify"
    printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$@" > "%s/notify.args"\n' "$work" > "$work/stub-notify/notify-send"
    chmod +x "$work/stub-notify/notify-send"
    notify_meeting
    linux_skill "$work/stub-notify" meeting-notify "$meeting" $'-первая\nTask<T> & b' || return 1
    [ "$(cat "$work/notify.args")" = "$(printf '%s\n' --app-name=MeetingAssistant --expire-time=25000 -- MeetingAssistant \
        '-первая Task&lt;T&gt; &amp; b')" ] || { cat "$work/notify.args"; return 1; }
}

linuxnotify_WhenMeetingHasNoMark_ShowsNothing() {
    home=$(mktemp -d "$work/home.XXXX")
    mkdir -p "$work/stub-notify"
    printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$@" > "%s/notify.args"\n' "$work" > "$work/stub-notify/notify-send"
    chmod +x "$work/stub-notify/notify-send"
    rm -f "$work/notify.args"
    new_meeting
    linux_skill "$work/stub-notify" meeting-notify "$meeting" 'текст' || return 1
    [ ! -e "$work/notify.args" ] || { echo "уведомление: $(cat "$work/notify.args")"; return 1; }
}

linuxnotify_WhenNoNotifySend_ExitsQuietly() {
    home=$(mktemp -d "$work/home.XXXX")
    local output
    notify_meeting
    output=$(linux_skill "$work/stub-none" meeting-notify "$meeting" 'текст' 2>&1) || { echo "отказ: $output"; return 1; }
    [ -z "$output" ] || { echo "вывод: $output"; return 1; }
}

release_WhenPluginVersionMatchesTag_PrintsVersion() {
    local version got
    for version in 1.2.3 1.2.3-rc.1; do
        printf '{\n  "name": "meeting",\n  "version": "%s",\n  "keywords": ["x"]\n}\n' "$version" > "$work/plugin.json"
        got=$(bash "$repo/scripts/release-version.sh" "v$version" "$work/plugin.json") || return 1
        [ "$got" = "$version" ] || { echo "получено: $got"; return 1; }
    done
}

release_WhenPluginVersionDiffers_Refuses() {
    printf '{ "name": "meeting", "version": "1.2.2" }\n' > "$work/plugin.json"
    if bash "$repo/scripts/release-version.sh" v1.2.3 "$work/plugin.json" > /dev/null 2> "$work/release.err"; then
        echo "отказа нет"
        return 1
    fi
    grep -q 'не совпадает' "$work/release.err" || { cat "$work/release.err"; return 1; }
}

# Так шаг выпуска зовёт CI: без второго аргумента, манифест — плагин репозитория.
release_WhenManifestNotGiven_ReadsRepositoryPlugin() {
    local version got
    version=$(grep -oE '"version": *"[^"]+"' "$repo/plugins/meeting/.claude-plugin/plugin.json" | grep -oE '[0-9][^"]*')
    got=$(cd "$work" && bash "$repo/scripts/release-version.sh" "v$version") || return 1
    [ "$got" = "$version" ] || { echo "получено: $got"; return 1; }
}

release_WhenManifestMissing_RefusesNamingIt() {
    if bash "$repo/scripts/release-version.sh" v1.2.3 "$work/нет.json" > /dev/null 2> "$work/release.err"; then
        echo "отказа нет"
        return 1
    fi
    grep -q 'Нет манифеста' "$work/release.err" || { cat "$work/release.err"; return 1; }
}

release_WhenPluginHasNoVersion_RefusesAsMismatch() {
    printf '{ "name": "meeting" }\n' > "$work/plugin.json"
    if bash "$repo/scripts/release-version.sh" v1.2.3 "$work/plugin.json" > /dev/null 2> "$work/release.err"; then
        echo "отказа нет"
        return 1
    fi
    grep -q 'не совпадает' "$work/release.err" || { cat "$work/release.err"; return 1; }
}

release_WhenTagIsNotVersion_Refuses() {
    printf '{ "name": "meeting", "version": "1.2.3" }\n' > "$work/plugin.json"
    local tag
    for tag in 1.2.3 v1.2 release-1.2.3; do
        if bash "$repo/scripts/release-version.sh" "$tag" "$work/plugin.json" > /dev/null 2>&1; then
            echo "отказа нет: $tag"
            return 1
        fi
    done
}

# stub_claude <пауза> <куски ответа…>: двойник `claude -p` — запрос (stdin), аргументы и системный промпт пишет в
# claude.prompt, claude.args и claude.system, ответ отдаёт строками stream-json по куску с паузой перед каждым. Кусок —
# уже в виде JSON-строки. Вызов описания экрана (с --input-format) пишет вход и аргументы в claude.describe.* и отвечает
# текстом по номеру вызова (stub_describe).
stub_claude() {
    local pause=$1 part
    shift
    : > "$work/claude.parts"
    for part in "$@"; do printf '%s\n' "$part" >> "$work/claude.parts"; done
    cat > "$work/claude" << EOF
#!/usr/bin/env bash
if [[ " \$* " == *" --input-format "* ]]; then
    number=\$(( \$(cat "$work/claude.describe.count" 2> /dev/null || echo 0) + 1 ))
    echo "\$number" > "$work/claude.describe.count"
    cat > "$work/claude.describe.input.\$number"
    # Что уже описано к началу вызова: второе описание начинается только после первого.
    cat "$meeting/screen.md" > "$work/claude.describe.seen.\$number" 2> /dev/null
    printf '%s\n' "\$*" >> "$work/claude.describe.args"
    sleep "\$(cat "$work/claude.describe.pause" 2> /dev/null || echo 0)"
    answer="$work/claude.describe.\$number"
    [ -f "\$answer" ] || answer="$work/claude.describe.last"
    printf '{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"%s"}}}\n' "\$(cat "\$answer" 2> /dev/null)"
    printf '{"type":"result","subtype":"success"}\n'
    exit 0
fi
cat > "$work/claude.prompt"
printf '%s\n' "\$*" >> "$work/claude.args"
while [ \$# -gt 0 ]; do
    [ "\$1" != --system-prompt-file ] || cp "\$2" "$work/claude.system"
    shift
done
while IFS= read -r part; do
    sleep $pause
    printf '{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"%s"}}}\n' "\$part"
done < "$work/claude.parts"
printf '{"type":"result","subtype":"success"}\n'
EOF
    chmod +x "$work/claude"
    rm -f "$work/claude.args" "$work/claude.prompt" "$work/claude.system" "$work"/claude.describe.*
    # Уведомление — заглушкой powershell.exe, которая копит тексты: видно, сколько их было. Как настоящий
    # powershell.exe, она читает свой stdin: унаследованный поток ответа она бы съела.
    mkdir -p "$work/stub-ps-many"
    printf '#!/usr/bin/env bash\ntimeout 2 cat > /dev/null\nprintf "%%s\\n" "$MEETING_NOTIFY_TEXT" >> "%s/notify.all"\n' "$work" > "$work/stub-ps-many/powershell.exe"
    chmod +x "$work/stub-ps-many/powershell.exe"
    rm -f "$work/notify.all"
}

# start_candidate: meeting-candidate на встрече $meeting с двойником claude, уведомления встречи включены; ждёт
# строку приветствия — строки, дописанные до неё, скрипт считает прошлыми. С --no-transcript встреча стартует без
# транскрипта: удалять его после старта нельзя, окно может проверить файл до удаления, а прочитать после.
start_candidate() {
    touch "$meeting/notify"
    [ "${1-}" = --no-transcript ] || : >> "$meeting/transcript.md"
    : >> "$meeting/events.log"
    MEETING_CLAUDE="$work/claude" PATH="$work/stub-ps-many:$PATH" \
        bash "$bin/meeting-candidate" "$meeting" > "$work/candidate.out" 2>&1 &
    candidate_pid=$!
    watchers+=("$candidate_pid")
    wait_lines "$work/candidate.out" 1
}

# say <номер> <Я|Собеседники> <текст>
say() {
    printf '%s\t1762774261.%03d\t[00:00:%02d] %s: %s\n' "$1" "$1" "$1" "$2" "$3" >> "$meeting/transcript.md"
}

# wait_file_text <файл> <текст>: ждёт, пока в файле появится текст.
wait_file_text() {
    local deadline=$((SECONDS + LIMIT_SECONDS))
    until grep -qF -- "$2" "$1" 2> /dev/null || [ $SECONDS -ge $deadline ]; do sleep 0.1; done
    grep -qF -- "$2" "$1" 2> /dev/null || { echo "нет «$2» в $(basename "$1"):"; cat "$1" 2> /dev/null; return 1; }
}

candidate_WhenInterviewerAsksWithoutQuestionMark_StreamsAnswerAndJournals() {
    new_meeting
    stub_claude 0.05 'Суть: опыт с Kafka' '\n- партиции \"по ключу\"' '\n- Да'
    start_candidate

    say 1 Собеседники 'Расскажите о своём опыте с Kafka.'
    end_of_recording 1

    expect_exit "$candidate_pid" 0 || return 1
    local expected
    expected=$(printf '## [00:00:01] Расскажите о своём опыте с Kafka.\n\nСуть: опыт с Kafka\n- партиции "по ключу"\n- Да')
    [ "$(cat "$meeting/candidate.md")" = "$expected" ] || { cat "$meeting/candidate.md"; return 1; }
    grep -qF -- '- партиции "по ключу"' "$work/candidate.out" || { cat "$work/candidate.out"; return 1; }
}

candidate_WhenOwnOrShortUtterance_DoesNotCallModel() {
    new_meeting
    stub_claude 0 'ответ'
    start_candidate

    say 1 Я 'Расскажу о своём опыте с Kafka подробно'
    say 2 Собеседники 'Да, хорошо'
    end_of_recording 2

    expect_exit "$candidate_pid" 0 || return 1
    [ ! -e "$work/claude.args" ] || { echo "модель вызвана: $(cat "$work/claude.args")"; return 1; }
    [ ! -e "$meeting/candidate.md" ] || { cat "$meeting/candidate.md"; return 1; }
}

candidate_WhenLinesBeforeStart_DoesNotAnswerThem() {
    new_meeting
    stub_claude 0 'ответ'
    say 1 Собеседники 'Расскажите о себе подробно'
    start_candidate

    end_of_recording 1

    expect_exit "$candidate_pid" 0 || return 1
    [ ! -e "$work/claude.args" ] || { echo "модель вызвана: $(cat "$work/claude.args")"; return 1; }
}

candidate_WhenNewUtteranceDuringAnswer_CancelsPreviousAnswer() {
    new_meeting
    stub_claude 0.6 'Суть: первая' '\n- тезис' '\n- ещё'
    start_candidate

    say 1 Собеседники 'Расскажите о своём опыте с Kafka.'
    wait_file_text "$work/candidate.out" 'Суть: первая' || return 1
    say 2 Собеседники 'А как вы делали партиционирование?'
    wait_file_text "$meeting/candidate.md" '[00:00:02]' || return 1
    end_of_recording 2

    expect_exit "$candidate_pid" 0 || return 1
    grep -qF 'Суть: первая … (прервано)' "$meeting/candidate.md" || { cat "$meeting/candidate.md"; return 1; }
    [ "$(grep -c '^## ' "$meeting/candidate.md")" -eq 2 ] || { cat "$meeting/candidate.md"; return 1; }
    [ "$(grep -c '' "$work/claude.args")" -eq 2 ] || { echo "вызовов: $(grep -c '' "$work/claude.args")"; return 1; }
}

candidate_WhenFirstLineComplete_NotifiesItOnce() {
    new_meeting
    stub_claude 0.05 'Суть: шардирование' '\n- тезис один' '\n- тезис два'
    start_candidate

    say 1 Собеседники 'Как бы вы масштабировали сервис?'
    end_of_recording 1

    expect_exit "$candidate_pid" 0 || return 1
    wait_file_text "$work/notify.all" 'Суть: шардирование' || return 1
    sleep 0.3
    [ "$(cat "$work/notify.all")" = "Суть: шардирование" ] || { cat "$work/notify.all"; return 1; }
}

candidate_WhenModelAnswersDash_JournalsNoAnswerWithoutNotification() {
    new_meeting
    stub_claude 0 '-'
    start_candidate

    say 1 Собеседники 'Подождите секунду, я найду ссылку'
    end_of_recording 1

    expect_exit "$candidate_pid" 0 || return 1
    grep -qF '(нет ответа)' "$meeting/candidate.md" || { cat "$meeting/candidate.md"; return 1; }
    sleep 0.3
    [ ! -e "$work/notify.all" ] || { echo "уведомление: $(cat "$work/notify.all")"; return 1; }
}

candidate_WhenModeAndNotesGiven_PassesModelContextAndNotes() {
    new_meeting
    stub_claude 0 'ответ'
    printf '{"mode": "candidate", "context": "системный \\"дизайн\\"", "model": "sonnet"}' > "$meeting/mode.json"
    printf '# резюме.md\n\nПять лет на .NET\n' > "$meeting/notes.md"
    start_candidate

    say 1 Собеседники 'Расскажите о своём опыте с .NET'
    end_of_recording 1

    expect_exit "$candidate_pid" 0 || return 1
    grep -q -- '--model sonnet --effort low' "$work/claude.args" || { cat "$work/claude.args"; return 1; }
    grep -qF 'Контекст собеседования: системный "дизайн"' "$work/claude.system" || { cat "$work/claude.system"; return 1; }
    grep -qF 'Пять лет на .NET' "$work/claude.system" || { cat "$work/claude.system"; return 1; }
    grep -qF 'Последняя реплика интервьюера: Расскажите о своём опыте с .NET' "$work/claude.prompt" ||
        { cat "$work/claude.prompt"; return 1; }
}

# stub_describe <номер вызова|last> <текст JSON-строкой>: ответ двойника на описание экрана; last — на вызовы без
# своего ответа. Вызывать после stub_claude: он чистит claude.describe.*.
stub_describe() {
    printf '%s' "$2" > "$work/claude.describe.$1"
}

# screen_change <чч-мм-сс> <содержимое>: смена экрана, как её пишет приложение, — снимок, затем строка screen.log.
screen_change() {
    mkdir -p "$meeting/screen"
    printf '%s' "$2" > "$meeting/screen/$1.png"
    printf '1762774270.000\t%s.png\n' "$1" >> "$meeting/screen.log"
}

candidate_WhenScreenChanged_DescribesItAndAddsItToNextAnswer() {
    new_meeting
    stub_claude 0 'Суть: складывает'
    stub_describe last 'Код:\n    return a + b'
    start_candidate

    screen_change 00-00-05 'снимок-один'
    wait_file_text "$meeting/screen.md" '## [00:00:05] экран' || return 1
    say 6 Собеседники 'Что делает этот код на экране?'
    end_of_recording 6

    expect_exit "$candidate_pid" 0 || return 1
    grep -q -- '--model haiku --effort low' "$work/claude.describe.args" || { cat "$work/claude.describe.args"; return 1; }
    grep -qF "$(printf 'снимок-один' | base64 -w0)" "$work/claude.describe.input.1" ||
        { cat "$work/claude.describe.input.1"; return 1; }
    grep -qF 'Экран встречи (описание снимка на [00:00:05]):' "$work/claude.prompt" || { cat "$work/claude.prompt"; return 1; }
    grep -qxF '    return a + b' "$work/claude.prompt" || { cat "$work/claude.prompt"; return 1; }
    # Код без задачи — не повод для подсказки: ответ один, на вопрос.
    [ "$(grep -c '^## ' "$meeting/candidate.md")" -eq 1 ] || { cat "$meeting/candidate.md"; return 1; }
}

candidate_WhenScreenModelSet_DescribesWithIt() {
    new_meeting
    stub_claude 0 'ответ'
    stub_describe last 'Код:\nx = 1'
    printf '{"mode": "candidate", "context": "", "model": "opus", "screenModel": "sonnet"}' > "$meeting/mode.json"
    start_candidate

    screen_change 00-00-05 'снимок'
    wait_file_text "$meeting/screen.md" '## [00:00:05] экран' || return 1
    end_of_recording 0

    expect_exit "$candidate_pid" 0 || return 1
    grep -q -- '--model sonnet --effort low' "$work/claude.describe.args" || { cat "$work/claude.describe.args"; return 1; }
}

candidate_WhenNewTaskOnScreen_HintsOnceWithoutQuestion() {
    new_meeting
    stub_claude 0 'Ход: хеш-таблица' '\n- O(n)'
    stub_describe 1 'Задача:\nНайти два числа с суммой target'
    # Та же задача другими пустыми строками — не новая задача.
    stub_describe 2 'Задача:\n\nНайти два числа с суммой target\n\nКод:\ndef two_sum(): pass'
    stub_describe 3 '-'
    start_candidate

    screen_change 00-00-05 'задача'
    wait_file_text "$meeting/candidate.md" '## [00:00:05] задача на экране' || return 1
    screen_change 00-00-20 'задача и код'
    wait_file_text "$meeting/screen.md" '## [00:00:20] экран' || return 1
    grep -qxF 'Повод: на экране новая задача.' "$work/claude.prompt" || { cat "$work/claude.prompt"; return 1; }
    grep -qxF 'Найти два числа с суммой target' "$work/claude.prompt" || { cat "$work/claude.prompt"; return 1; }
    screen_change 00-00-35 'звонок'
    wait_file_text "$meeting/screen.md" '## [00:00:35] экран' || return 1
    sleep 0.5
    say 36 Собеседники 'Как бы вы решили эту задачу?'
    wait_file_text "$meeting/candidate.md" '## [00:00:36]' || return 1
    end_of_recording 36

    expect_exit "$candidate_pid" 0 || return 1
    # Та же задача с кодом и экран без задачи подсказки не дают; второй ответ — на вопрос.
    [ "$(grep -c '^## ' "$meeting/candidate.md")" -eq 2 ] || { cat "$meeting/candidate.md"; return 1; }
    [ "$(grep -c '' "$work/claude.args")" -eq 2 ] || { cat "$work/claude.args"; return 1; }
    grep -qF 'новая задача на экране' "$work/claude.system" || { cat "$work/claude.system"; return 1; }
    grep -qxF '(нет задачи и кода)' "$meeting/screen.md" || { cat "$meeting/screen.md"; return 1; }
    # Экран без задачи прошлое описание не стирает: вопрос получает задачу и код.
    grep -qF 'Экран встречи (описание снимка на [00:00:20]):' "$work/claude.prompt" || { cat "$work/claude.prompt"; return 1; }
    grep -qxF 'def two_sum(): pass' "$work/claude.prompt" || { cat "$work/claude.prompt"; return 1; }
    ! grep -qF '(нет задачи и кода)' "$work/claude.prompt" || { cat "$work/claude.prompt"; return 1; }
}

candidate_WhenScreenWithoutTaskBetweenSameTasks_HintsOnce() {
    new_meeting
    stub_claude 0 'Ход: хеш-таблица'
    stub_describe 1 'Задача:\nНайти два числа с суммой target'
    stub_describe 2 'Код:\ndef two_sum(): pass'
    stub_describe 3 'Задача:\nНайти два числа с суммой target'
    start_candidate

    screen_change 00-00-05 'задача'
    wait_file_text "$meeting/candidate.md" '## [00:00:05] задача на экране' || return 1
    screen_change 00-00-20 'редактор'
    wait_file_text "$meeting/screen.md" '## [00:00:20] экран' || return 1
    screen_change 00-00-35 'снова задача'
    wait_file_text "$meeting/screen.md" '## [00:00:35] экран' || return 1
    sleep 0.5
    end_of_recording 0

    expect_exit "$candidate_pid" 0 || return 1
    # С условия ушли в редактор и вернулись — та же задача, подсказка одна.
    [ "$(grep -c '^## ' "$meeting/candidate.md")" -eq 1 ] || { cat "$meeting/candidate.md"; return 1; }
}

candidate_WhenScreenChangesDuringDescription_DescribesOnlyLatestAfterIt() {
    new_meeting
    stub_claude 0 'ответ'
    stub_describe last 'Код:\nx = 1'
    echo 0.6 > "$work/claude.describe.pause"
    start_candidate

    screen_change 00-00-05 'первый'
    wait_file_text "$work/claude.describe.count" 1 || return 1
    screen_change 00-00-06 'второй'
    screen_change 00-00-07 'третий'
    wait_file_text "$meeting/screen.md" '## [00:00:07] экран' || return 1
    sleep 1
    end_of_recording 0

    expect_exit "$candidate_pid" 0 || return 1
    # Первое описание дописано, а не оборвано; промежуточная смена пропущена.
    grep -qF '## [00:00:05] экран' "$meeting/screen.md" || { cat "$meeting/screen.md"; return 1; }
    ! grep -qF '[00:00:06]' "$meeting/screen.md" || { cat "$meeting/screen.md"; return 1; }
    [ "$(cat "$work/claude.describe.count")" = 2 ] || { echo "описаний: $(cat "$work/claude.describe.count")"; return 1; }
    grep -qF '## [00:00:05] экран' "$work/claude.describe.seen.2" || { echo "второе описание началось раньше конца первого"; return 1; }
    grep -qF "$(printf 'третий' | base64 -w0)" "$work/claude.describe.input.2" ||
        { cat "$work/claude.describe.input.2"; return 1; }
}

candidate_WhenScreenBeforeStart_DescribesLatestOfThem() {
    new_meeting
    stub_claude 0 'ответ'
    stub_describe last 'Код:\nx = 1'
    screen_change 00-00-00 'старый'
    screen_change 00-00-10 'последний до окна'
    start_candidate

    wait_file_text "$meeting/screen.md" '## [00:00:10] экран' || return 1
    end_of_recording 0

    expect_exit "$candidate_pid" 0 || return 1
    [ "$(cat "$work/claude.describe.count")" = 1 ] || { echo "описаний: $(cat "$work/claude.describe.count")"; return 1; }
}

candidate_WhenTaskOnScreenBeforeAnyUtterance_HintsWithoutTranscriptErrors() {
    new_meeting
    stub_claude 0 'Ход: хеш-таблица'
    stub_describe last 'Задача:\nНайти два числа с суммой target'
    start_candidate --no-transcript

    screen_change 00-00-05 'задача'
    wait_file_text "$meeting/candidate.md" '## [00:00:05] задача на экране' || return 1
    end_of_recording 0

    expect_exit "$candidate_pid" 0 || return 1
    ! grep -qF 'transcript.md' "$work/candidate.out" || { cat "$work/candidate.out"; return 1; }
}

candidate_WhenDescriptionModelFails_ShowsReasonAndWritesNothing() {
    new_meeting
    stub_claude 0 'ответ'
    stub_describe last ''
    start_candidate

    screen_change 00-00-05 'снимок'
    wait_file_text "$work/candidate.out" '(экран [00:00:05]: модель не ответила' || return 1
    end_of_recording 0

    expect_exit "$candidate_pid" 0 || return 1
    [ ! -e "$meeting/screen.md" ] || { cat "$meeting/screen.md"; return 1; }
}

candidate_WhenRecordingEndsDuringDescription_WritesNoPartialDescription() {
    new_meeting
    stub_claude 0 'ответ'
    stub_describe last 'Код:\nx = 1'
    echo 3 > "$work/claude.describe.pause"
    start_candidate

    screen_change 00-00-05 'снимок'
    wait_file_text "$work/claude.describe.count" 1 || return 1
    end_of_recording 0

    expect_exit "$candidate_pid" 0 || return 1
    [ ! -e "$meeting/screen.md" ] || { cat "$meeting/screen.md"; return 1; }
}

candidate_WhenUtteranceHasExactlyMinimumWords_CallsModel() {
    new_meeting
    stub_claude 0 'ответ'
    start_candidate

    say 1 Собеседники 'А почему так?'
    end_of_recording 1

    expect_exit "$candidate_pid" 0 || return 1
    [ -e "$work/claude.args" ] || { echo "модель не вызвана на 3 слова"; return 1; }
}

candidate_WhenMeetingNotifyOff_AnswersWithoutNotification() {
    new_meeting
    stub_claude 0 'Да, через outbox'
    start_candidate
    rm "$meeting/notify"

    say 1 Собеседники 'Вы использовали outbox раньше?'
    end_of_recording 1

    expect_exit "$candidate_pid" 0 || return 1
    grep -qF 'Да, через outbox' "$meeting/candidate.md" || { cat "$meeting/candidate.md"; return 1; }
    sleep 0.3
    [ ! -e "$work/notify.all" ] || { echo "уведомление: $(cat "$work/notify.all")"; return 1; }
}

candidate_WhenAnswerIsOneLine_NotifiesIt() {
    new_meeting
    stub_claude 0 'Да, через outbox'
    start_candidate

    say 1 Собеседники 'Вы использовали outbox раньше?'
    end_of_recording 1

    expect_exit "$candidate_pid" 0 || return 1
    wait_file_text "$work/notify.all" 'Да, через outbox' || return 1
}

candidate_WhenModelFails_ShowsReasonInWindowAndJournal() {
    new_meeting
    stub_claude 0 'ответ'
    printf '#!/usr/bin/env bash\ncat > /dev/null\necho "Invalid API key" >&2\nexit 1\n' > "$work/claude"
    start_candidate

    say 1 Собеседники 'Расскажите о своём опыте с Kafka.'
    end_of_recording 1

    expect_exit "$candidate_pid" 0 || return 1
    grep -qF '(модель не ответила: Invalid API key' "$meeting/candidate.md" || { cat "$meeting/candidate.md"; return 1; }
    grep -qF '(модель не ответила: Invalid API key' "$work/candidate.out" || { cat "$work/candidate.out"; return 1; }
}

# Закрытое окно рвёт терминал: script(1) даёт окну свой псевдотерминал, убитый script — закрытое окно.
candidate_WhenWindowClosed_StopsCallingModel() {
    new_meeting
    stub_claude 0 'ответ'
    : > "$meeting/transcript.md"
    : > "$meeting/events.log"
    MEETING_CLAUDE="$work/claude" PATH="$work/stub-ps-many:$PATH" \
        script -qfc "bash '$bin/hint-window' '$meeting' '$work/claude'" /dev/null > /dev/null 2>&1 &
    local window=$!
    sleep 2

    kill -9 "$window"
    wait "$window" 2> /dev/null
    sleep 1
    say 1 Собеседники 'Расскажите о своём опыте с Kafka.'
    sleep 2

    [ ! -e "$work/claude.args" ] || { echo "модель вызвана после закрытия окна"; return 1; }
}

candidate_WhenNoModeJson_UsesOpus() {
    new_meeting
    stub_claude 0 'ответ'
    start_candidate

    say 1 Собеседники 'Расскажите о своём опыте с .NET'
    end_of_recording 1

    expect_exit "$candidate_pid" 0 || return 1
    grep -q -- '--model opus --effort low' "$work/claude.args" || { cat "$work/claude.args"; return 1; }
}

# stub_mode_tools: claude для meeting-mode (в PATH) и powershell.exe, который пишет переменные окна в window.env.
stub_mode_tools() {
    mkdir -p "$work/stub-mode"
    printf '#!/usr/bin/env bash\nexit 0\n' > "$work/stub-mode/claude"
    cat > "$work/stub-mode/powershell.exe" << EOF
#!/usr/bin/env bash
printf '%s\n' "\$MEETING_WINDOW_PROGRAM" "\$MEETING_WINDOW_DISTRO" "\$MEETING_WINDOW_SCRIPT" "\$MEETING_WINDOW_DIR" \
    "\$MEETING_WINDOW_CLAUDE" > "$work/window.env"
printf '%s\n' "\$WSLENV" > "$work/window.wslenv"
EOF
    chmod +x "$work/stub-mode/claude" "$work/stub-mode/powershell.exe"
    rm -f "$work/window.env" "$work/window.wslenv"
}

mode_WhenContextNotesAndModel_WritesThemIntoMeeting() {
    new_meeting
    stub_mode_tools
    printf 'Пять лет на .NET\n' > "$work/резюме.md"
    printf 'Компания делает платежи\n' > "$work/о компании.md"

    PATH="$work/stub-mode:$PATH" WSL_DISTRO_NAME=Test bash "$bin/meeting-mode" "$meeting" candidate \
        --context 'бэкенд, "системный" дизайн \ кэш' --notes "$work/резюме.md" --notes "$work/о компании.md" \
        --model sonnet --screen-model opus || return 1

    [ "$(bash "$bin/current-field" "$meeting/mode.json" mode)" = candidate ] || { cat "$meeting/mode.json"; return 1; }
    [ "$(bash "$bin/current-field" "$meeting/mode.json" screenModel)" = opus ] || { cat "$meeting/mode.json"; return 1; }
    [ "$(bash "$bin/current-field" "$meeting/mode.json" context)" = 'бэкенд, "системный" дизайн \ кэш' ] ||
        { cat "$meeting/mode.json"; return 1; }
    [ "$(bash "$bin/current-field" "$meeting/mode.json" model)" = sonnet ] || { cat "$meeting/mode.json"; return 1; }
    local expected
    expected=$(printf '# резюме.md\n\nПять лет на .NET\n\n\n# о компании.md\n\nКомпания делает платежи')
    [ "$(cat "$meeting/notes.md")" = "$expected" ] || { cat "$meeting/notes.md"; return 1; }
}

mode_WhenNoOptions_WritesOpusAndNoNotes() {
    new_meeting
    stub_mode_tools
    printf 'старые заметки\n' > "$meeting/notes.md"

    PATH="$work/stub-mode:$PATH" WSL_DISTRO_NAME=Test bash "$bin/meeting-mode" "$meeting" candidate || return 1

    [ "$(bash "$bin/current-field" "$meeting/mode.json" model)" = opus ] || { cat "$meeting/mode.json"; return 1; }
    [ "$(bash "$bin/current-field" "$meeting/mode.json" screenModel)" = haiku ] || { cat "$meeting/mode.json"; return 1; }
    [ "$(bash "$bin/current-field" "$meeting/mode.json" context)" = "" ] || { cat "$meeting/mode.json"; return 1; }
    [ ! -e "$meeting/notes.md" ] || { echo "notes.md остался"; return 1; }
}

mode_WhenUnknownModeOrMissingNotes_RefusesWithoutWriting() {
    new_meeting
    stub_mode_tools
    if PATH="$work/stub-mode:$PATH" bash "$bin/meeting-mode" "$meeting" recruiter 2> /dev/null; then
        echo "режим recruiter принят"
        return 1
    fi
    if PATH="$work/stub-mode:$PATH" bash "$bin/meeting-mode" "$meeting" candidate --notes "$work/нет.md" 2> /dev/null; then
        echo "нет заметок — принято"
        return 1
    fi
    [ ! -e "$meeting/mode.json" ] || { cat "$meeting/mode.json"; return 1; }
    [ ! -e "$work/window.env" ] || { echo "окно открыто"; return 1; }
}

mode_WhenInWsl_OpensWindowInSameDistroWithMeetingAndClaude() {
    new_meeting
    stub_mode_tools

    PATH="$work/stub-mode:$PATH" WSL_DISTRO_NAME='Ubuntu-24.04' WSLENV=USERPROFILE/p \
        bash "$bin/meeting-mode" "$meeting" candidate || return 1

    local expected
    expected=$(printf '%s\n' wsl.exe 'Ubuntu-24.04' "$bin/hint-window" "$meeting" "$work/stub-mode/claude")
    [ "$(cat "$work/window.env")" = "$expected" ] || { cat "$work/window.env"; return 1; }
    grep -q '^USERPROFILE/p:MEETING_WINDOW_PROGRAM:' "$work/window.wslenv" || { cat "$work/window.wslenv"; return 1; }
}

modegitbash_WhenInGitBash_OpensGitBashWindowWithWindowsPaths() {
    new_meeting
    stub_mode_tools

    PATH="$work/stub-mode:$PATH" bash "$bin/meeting-mode" "$meeting" candidate || return 1

    local expected
    expected=$(printf '%s\n' "$(cygpath -w "$(command -v bash)")" '' "$(cygpath -w "$bin/hint-window")" \
        "$(cygpath -w "$meeting")" "$(cygpath -w "$work/stub-mode/claude")")
    [ "$(cat "$work/window.env")" = "$expected" ] || { cat "$work/window.env"; return 1; }
}

linuxmode_WhenTerminalPresent_OpensCandidateWindowWithMeetingAndClaude() {
    home=$(mktemp -d "$work/home.XXXX")
    new_meeting
    mkdir -p "$work/stub-lmode"
    printf '#!/usr/bin/env bash\nexit 0\n' > "$work/stub-lmode/claude"
    printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$@" > "%s/terminal.args"\n' "$work" > "$work/stub-lmode/xterm"
    chmod +x "$work/stub-lmode/claude" "$work/stub-lmode/xterm"
    rm -f "$work/terminal.args"

    linux_skill "$work/stub-lmode" meeting-mode "$meeting" candidate || return 1

    local expected
    expected=$(printf '%s\n' -e bash -c 'bash "$1" "$2" "$3"' подсказки "$bin/hint-window" "$meeting" \
        "$work/stub-lmode/claude")
    [ "$(cat "$work/terminal.args")" = "$expected" ] || { cat "$work/terminal.args"; return 1; }
}

linuxmode_WhenNoTerminal_RefusesWithCommandToRun() {
    home=$(mktemp -d "$work/home.XXXX")
    new_meeting
    mkdir -p "$work/stub-lmode-none"
    printf '#!/usr/bin/env bash\nexit 0\n' > "$work/stub-lmode-none/claude"
    chmod +x "$work/stub-lmode-none/claude"

    if linux_skill "$work/stub-lmode-none" meeting-mode "$meeting" candidate 2> "$work/mode.err"; then
        echo "отказа нет"
        return 1
    fi
    grep -qF "$bin/hint-window" "$work/mode.err" || { cat "$work/mode.err"; return 1; }
}

watch_WhenAnswerEndEvent_DoesNotWakeSessionAndGivesLinesWithNextEvent() {
    new_meeting
    utterance 1
    attach_watch "$work/project" "$work/out" || return 1

    utterance 2
    printf '1762774262.002\t2\tконец ответа\n' >> "$meeting/events.log"
    utterance 3
    event 3

    expect_output "$work/out" "$(event_header 3)" "$(line 1)" "$(line 2)" "$(line 3)"
}

mark_WhenCalled_AppendsEpochLine() {
    new_meeting
    bash "$bin/meeting-mark" "$meeting" || return 1
    bash "$bin/meeting-mark" "$meeting" || return 1

    [ "$(wc -l < "$meeting/marks.log")" -eq 2 ] || { cat "$meeting/marks.log"; return 1; }
    grep -qvE '^[0-9]+\.[0-9]+$' "$meeting/marks.log" && { cat "$meeting/marks.log"; return 1; }
    return 0
}

# start_interviewer: meeting-interviewer на встрече $meeting с двойником claude, уведомления встречи включены; ждёт
# строку приветствия.
start_interviewer() {
    touch "$meeting/notify"
    : >> "$meeting/transcript.md"
    : >> "$meeting/events.log"
    MEETING_CLAUDE="$work/claude" PATH="$work/stub-ps-many:$PATH" \
        bash "$bin/meeting-interviewer" "$meeting" > "$work/interviewer.out" 2>&1 &
    interviewer_pid=$!
    watchers+=("$interviewer_pid")
    wait_lines "$work/interviewer.out" 1
}

answer_end() {
    printf '1762774262.%03d\t%s\tконец ответа\n' "$1" "$1" >> "$meeting/events.log"
}

# answer_part <файл запроса>: часть запроса модели после «Ответ кандидата:».
answer_part() {
    sed -n '/^Ответ кандидата:$/,$p' "$1" | tail -n +2
}

interviewer_WhenTaskOnScreen_AddsItToHintWithoutOwnHint() {
    new_meeting
    printf '{"mode": "interviewer", "context": "", "model": "opus"}\n' > "$meeting/mode.json"
    stub_claude 0 'верно — три указателя'
    stub_describe last 'Задача:\nРазвернуть связный список'
    start_interviewer

    screen_change 00-00-05 'задача'
    wait_file_text "$meeting/screen.md" '## [00:00:05] экран' || return 1
    sleep 0.5
    [ ! -e "$work/claude.args" ] || { echo "подсказка на задачу: $(cat "$work/claude.args")"; return 1; }
    say 6 Собеседники 'Я бы развернул его тремя указателями, за один проход.'
    answer_end 6
    end_of_recording 6

    expect_exit "$interviewer_pid" 0 || return 1
    grep -qxF 'Развернуть связный список' "$work/claude.prompt" || { cat "$work/claude.prompt"; return 1; }
    grep -qF 'код кандидата с экрана' "$work/claude.system" || { cat "$work/claude.system"; return 1; }
}

interviewer_WhenAnswerEnds_HintsOnCandidateLinesAndJournals() {
    new_meeting
    printf '{"mode": "interviewer", "context": "бэкенд", "model": "sonnet"}\n' > "$meeting/mode.json"
    stub_claude 0.05 'неполно — нет идемпотентности' '\n- Что при повторе сообщения?'
    start_interviewer

    say 1 Я 'Как вы гарантируете доставку событий?'
    say 2 Собеседники 'Пишем событие в outbox в той же транзакции.'
    say 3 Собеседники 'Потом отдельный процесс публикует.'
    answer_end 3
    end_of_recording 3

    expect_exit "$interviewer_pid" 0 || return 1
    local expected
    expected=$(printf '## [00:00:03] конец ответа\n\nнеполно — нет идемпотентности\n- Что при повторе сообщения?')
    [ "$(cat "$meeting/interviewer.md")" = "$expected" ] || { cat "$meeting/interviewer.md"; return 1; }
    expected=$(printf '%s\n' 'Пишем событие в outbox в той же транзакции.' 'Потом отдельный процесс публикует.')
    [ "$(answer_part "$work/claude.prompt")" = "$expected" ] || { cat "$work/claude.prompt"; return 1; }
    grep -qF 'Как вы гарантируете доставку событий?' "$work/claude.prompt" || { cat "$work/claude.prompt"; return 1; }
    grep -qF 'подсказываешь интервьюеру' "$work/claude.system" || { cat "$work/claude.system"; return 1; }
    grep -qF 'бэкенд' "$work/claude.system" || { cat "$work/claude.system"; return 1; }
    grep -qF -- '--model sonnet' "$work/claude.args" || { cat "$work/claude.args"; return 1; }
    wait_file_text "$work/notify.all" 'неполно — нет идемпотентности' || return 1
    [ "$(cat "$work/notify.all")" = 'неполно — нет идемпотентности' ] || { cat "$work/notify.all"; return 1; }
}

interviewer_WhenOthersSpeakWithoutAnswerEnd_DoesNotCallModel() {
    new_meeting
    stub_claude 0 'ответ'
    start_interviewer

    say 1 Собеседники 'Пишем событие в outbox в той же транзакции.'
    say 2 Собеседники 'Потом отдельный процесс публикует.'
    event 2
    end_of_recording 2

    expect_exit "$interviewer_pid" 0 || return 1
    [ ! -e "$work/claude.args" ] || { echo "модель вызвана: $(cat "$work/claude.args")"; return 1; }
}

interviewer_WhenMarkWritten_HintsOnAnswerSoFar() {
    new_meeting
    stub_claude 0 'Верно — по делу'
    start_interviewer

    say 1 Собеседники 'Пишем событие в outbox в той же транзакции.'
    wait_lines "$work/interviewer.out" 1
    bash "$bin/meeting-mark" "$meeting"
    wait_file_text "$meeting/interviewer.md" 'Верно — по делу' || return 1
    end_of_recording 1

    expect_exit "$interviewer_pid" 0 || return 1
    grep -qF '## [00:00:01] оцени' "$meeting/interviewer.md" || { cat "$meeting/interviewer.md"; return 1; }
}

interviewer_WhenMarkDuringHint_CancelsItAndKeepsAnswerStart() {
    new_meeting
    stub_claude 0.4 'неполно' '\n- раз' '\n- два' '\n- три'
    start_interviewer

    say 1 Собеседники 'Пишем событие в outbox в той же транзакции.'
    answer_end 1
    wait_file_text "$work/interviewer.out" 'неполно' || return 1
    say 2 Собеседники 'И ещё храним ключ идемпотентности.'
    bash "$bin/meeting-mark" "$meeting"
    wait_file_text "$work/interviewer.out" '(прервано)' || return 1
    end_of_recording 2

    expect_exit "$interviewer_pid" 0 || return 1
    local expected
    expected=$(printf '%s\n' 'Пишем событие в outbox в той же транзакции.' 'И ещё храним ключ идемпотентности.')
    [ "$(answer_part "$work/claude.prompt")" = "$expected" ] || { cat "$work/claude.prompt"; return 1; }
}

interviewer_WhenHintCompleted_NextAnswerStartsAfterIt() {
    new_meeting
    stub_claude 0 '-'
    start_interviewer

    say 1 Собеседники 'Пишем событие в outbox в той же транзакции.'
    answer_end 1
    wait_file_text "$meeting/interviewer.md" '(нет подсказки)' || return 1
    say 2 Собеседники 'И ещё храним ключ идемпотентности.'
    answer_end 2
    end_of_recording 2

    expect_exit "$interviewer_pid" 0 || return 1
    [ "$(answer_part "$work/claude.prompt")" = 'И ещё храним ключ идемпотентности.' ] || { cat "$work/claude.prompt"; return 1; }
    [ ! -e "$work/notify.all" ] || { echo "уведомление на «-»: $(cat "$work/notify.all")"; return 1; }
}

interviewer_WhenAnswerEndBeforeItsLine_WaitsForLine() {
    new_meeting
    stub_claude 0 'верно'
    start_interviewer

    say 1 Собеседники 'Пишем событие в outbox в той же транзакции.'
    answer_end 2
    sleep 1
    say 2 Собеседники 'Потом отдельный процесс публикует.'
    wait_file_text "$meeting/interviewer.md" 'верно' || return 1
    end_of_recording 2

    expect_exit "$interviewer_pid" 0 || return 1
    local expected
    expected=$(printf '%s\n' 'Пишем событие в outbox в той же транзакции.' 'Потом отдельный процесс публикует.')
    [ "$(answer_part "$work/claude.prompt")" = "$expected" ] || { cat "$work/claude.prompt"; return 1; }
}

interviewer_WhenMarkRightAfterHint_DoesNotCallModel() {
    new_meeting
    stub_claude 0 'верно'
    start_interviewer

    say 1 Собеседники 'Пишем событие в outbox в той же транзакции.'
    answer_end 1
    wait_file_text "$meeting/interviewer.md" 'верно' || return 1
    bash "$bin/meeting-mark" "$meeting"
    wait_file_text "$work/interviewer.out" 'нового ответа кандидата нет' || return 1
    end_of_recording 1

    expect_exit "$interviewer_pid" 0 || return 1
    [ "$(wc -l < "$work/claude.args")" -eq 1 ] || { cat "$work/claude.args"; return 1; }
}

interviewer_WhenModelFailed_NextHintKeepsAnswerStart() {
    new_meeting
    stub_claude 0 'неполно'
    mv "$work/claude" "$work/claude.ok"
    printf '#!/usr/bin/env bash\nif [ -e "%s/claude.failed" ]; then exec "%s/claude.ok" "$@"; fi\n: > "%s/claude.failed"\ncat > /dev/null\necho "Invalid API key" >&2\nexit 1\n' \
        "$work" "$work" "$work" > "$work/claude"
    chmod +x "$work/claude"
    rm -f "$work/claude.failed"
    start_interviewer

    say 1 Собеседники 'Пишем событие в outbox в той же транзакции.'
    answer_end 1
    wait_file_text "$meeting/interviewer.md" '(модель не ответила' || return 1
    say 2 Собеседники 'И ещё храним ключ идемпотентности.'
    bash "$bin/meeting-mark" "$meeting"
    wait_file_text "$meeting/interviewer.md" 'неполно' || return 1
    end_of_recording 2

    expect_exit "$interviewer_pid" 0 || return 1
    local expected
    expected=$(printf '%s\n' 'Пишем событие в outbox в той же транзакции.' 'И ещё храним ключ идемпотентности.')
    [ "$(answer_part "$work/claude.prompt")" = "$expected" ] || { cat "$work/claude.prompt"; return 1; }
}

interviewer_WhenFirstLineIsNotAssessment_JournalsNoHintWithoutNotification() {
    new_meeting
    stub_claude 0 'Ответ оборван — оценивать нечего.' '\n- Что дальше?'
    start_interviewer

    say 1 Собеседники 'Пишем событие в outbox в той же транзакции.'
    answer_end 1
    end_of_recording 1

    expect_exit "$interviewer_pid" 0 || return 1
    [ "$(cat "$meeting/interviewer.md")" = "$(printf '## [00:00:01] конец ответа\n\n(нет подсказки)')" ] ||
        { cat "$meeting/interviewer.md"; return 1; }
    sleep 0.3
    [ ! -e "$work/notify.all" ] || { echo "уведомление: $(cat "$work/notify.all")"; return 1; }
}

hintwindow_WhenInterviewerMode_RunsInterviewerWindow() {
    new_meeting
    printf '{"mode": "interviewer", "context": "", "model": "opus"}\n' > "$meeting/mode.json"
    stub_claude 0 'ответ'
    : > "$meeting/transcript.md"
    end_of_recording 0

    PATH="$work/stub-ps-many:$PATH" bash "$bin/hint-window" "$meeting" "$work/claude" < /dev/null > "$work/window.out" 2>&1
    grep -qF 'Подсказки интервьюеру' "$work/window.out" || { cat "$work/window.out"; return 1; }
}

mode_WhenInterviewer_WritesModeAndOpensHintWindow() {
    new_meeting
    stub_mode_tools

    PATH="$work/stub-mode:$PATH" WSL_DISTRO_NAME='Ubuntu-24.04' bash "$bin/meeting-mode" "$meeting" interviewer \
        --context 'бэкенд' || return 1

    [ "$(bash "$bin/current-field" "$meeting/mode.json" mode)" = interviewer ] || { cat "$meeting/mode.json"; return 1; }
    grep -qxF "$bin/hint-window" "$work/window.env" || { cat "$work/window.env"; return 1; }
}

for test in $(declare -F | awk '{ print $3 }' | grep -E '^[a-z]+_When'); do
    run "$test"
done

echo "итого: $((passed + failed)), упало: $failed, пропущено: $skipped"
[ "$passed" -gt 0 ] || { echo "ни одного прогнанного теста"; exit 1; }
[ "$failed" -eq 0 ]
