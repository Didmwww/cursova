# PS Terminal

Термінал для PowerShell і консольних програм Windows. Це настільна програма на WPF (.NET 10) з окремим сервером сесій. Термінал запускає справжні процеси через псевдоконсоль Windows (ConPTY), тому PowerShell, `cmd`, `ping`, `git`, `ssh`, `vim` та інші консольні програми працюють так само, як у Windows Terminal.

![PS Terminal: вкладки і розділене вікно](docs/screenshot.png)

## Можливості

- **Команди PowerShell і виконувані файли.** У вкладці можна відкрити Windows PowerShell 5.1, PowerShell 7 (якщо встановлено) або командний рядок. Діалог «Запустити файл» (Ctrl+Shift+O) запускає `.exe`, `.com`, `.bat`, `.cmd` і скрипти `.ps1` за шляхом або за іменем з `PATH`.
- **Кілька терміналів.** Можна відкривати вкладки й розділяти вікно праворуч або вниз на скільки завгодно панелей. Межі панелей можна перетягувати, фокус між панелями переходить через Alt+стрілки. Є також окремі вікна (Ctrl+Shift+N).
- **Кольори синтаксису.** Можна налаштувати колір кожної з 15 конструкцій PowerShell: команди, параметри, рядки, змінні, числа, оператори, ключові слова, типи, члени, коментарі, помилки, виділення тощо. Підсвітку робить PSReadLine. Відкриті сесії підхоплюють нові кольори без перезапуску, перед наступним запрошенням.
- **Теми.** Доступні Campbell, PowerShell (синій фон), One Half Dark, Solarized Dark, Solarized Light і «Київська ніч». Тема задає палітру терміналу, кольори синтаксису і кольори вікна, включно з темним заголовком Windows 11.
- **Фон вікна:** суцільний колір, градієнт під будь-яким кутом або зображення з регульованою прозорістю.
- **Розмір вікна.** Початковий розмір задається в символах (стовпці × рядки), як у справжніх терміналах. Його можна застосувати до вже відкритого вікна. Є запуск розгорнутим і повноекранний режим (F11).
- **Шрифт і курсор.** Можна вибрати будь-який моноширинний шрифт і його розмір; масштаб кожної панелі змінюється окремо через Ctrl+колесо. Курсор має чотири форми і може блимати. Програми можуть міняти форму курсора самі через DECSCUSR.
- **Повноцінна емуляція VT/xterm:**
  - 16, 256 і 24-бітні кольори, жирний, курсив, підкреслення, закреслення, інверсія;
  - альтернативний екран (vim, less, htop) і області прокрутки;
  - вставка й видалення рядків і символів;
  - широкі символи (CJK, емодзі), кирилиця;
  - псевдографіка DEC, режим bracketed paste;
  - звіти миші (SGR), події фокуса, відповіді DSR/DA;
  - заголовок вікна через OSC 0/2 і поточна тека через OSC 9;9.
- **Як у звичайному терміналі:**
  - історія прокрутки до 100 000 рядків (Shift+колесо гортає сторінками) і пошук у виводі (Ctrl+Shift+F);
  - виділення символами, словами (подвійний клік), рядками (потрійний клік) і прямокутним блоком (Alt);
  - копіювання та вставлення: Ctrl+C копіює, якщо є виділення, інакше надсилає ^C; права кнопка миші копіює або вставляє;
  - перетягнутий у вікно файл вставляється як шлях;
  - палітра команд (Ctrl+Shift+P).

## Вимоги

| | |
|---|---|
| ОС | Windows 10 1809 або новіша, чи Windows 11 (потрібен ConPTY). На старіших системах сервер переходить у режим перенаправлених потоків. |
| Для запуску | .NET 10 Desktop Runtime. Збірка з `-SelfContained` працює і без нього. |
| Для збирання | .NET 10 SDK |
| PowerShell | Windows PowerShell 5.1 з PSReadLine (є в Windows) або PowerShell 7 |

## Збирання і запуск

```powershell
.\build.ps1 -Run                       # зібрати, прогнати тести і запустити
.\build.ps1 -Configuration Release     # Release-збірка в bin\Release
.\publish.ps1                          # готова тека publish\PsTerminal
.\publish.ps1 -SelfContained           # те саме, але з вбудованим .NET
```

Або безпосередньо:

```powershell
dotnet build PsTerminal.sln
dotnet test PsTerminal.sln
.\bin\Debug\PsTerminal.exe
```

Клієнт `PsTerminal.exe` і сервер `PsTerminal.Server.exe` збираються в одну теку (`bin\<Конфігурація>`). Клієнт сам запускає сервер, коли той потрібен. Такий сервер завершується через 20 секунд після закриття останнього вікна.

### Параметри командного рядка

```text
PsTerminal.exe [--profile powershell|pwsh|cmd] [--dir ТЕКА] [--run ФАЙЛ [--args "АРГУМЕНТИ"]] [ФАЙЛ]

PsTerminal.Server.exe [--auto-exit] [--backend pipes]
```

- `--profile`: з якою оболонкою відкрити першу вкладку.
- `--dir`: початкова тека.
- `--run` (або просто шлях до файлу): одразу запустити програму або скрипт `.ps1`.
- Сервер, запущений вручну, працює, доки його не зупинять (Ctrl+C). Ключ `--backend pipes` вмикає запасну реалізацію без ConPTY.
- Змінна середовища `PSTERMINAL_CONFIG_DIR` задає окрему теку налаштувань (портативний режим).

## Архітектура

Рішення складається з чотирьох проєктів і тестів:

| Проєкт | Призначення |
|---|---|
| [`PsTerminal.Protocol`](src/PsTerminal.Protocol) | Спільний протокол клієнт-сервер: типи повідомлень, кадри, кодек |
| [`PsTerminal.Server`](src/PsTerminal.Server) | Сервер сесій: іменований канал, ConPTY, запуск процесів |
| [`PsTerminal.Core`](src/PsTerminal.Core) | Емулятор терміналу (інтерпретатор VT), буфер екрана, теми |
| [`PsTerminal.App`](src/PsTerminal.App) | WPF-клієнт: вікна, вкладки, панелі, рендеринг, налаштування, команди |
| [`PsTerminal.Tests`](tests/PsTerminal.Tests) | xUnit-тести інтерпретатора, протоколу і сервера (зокрема реальний PowerShell через ConPTY) |

```mermaid
flowchart LR
    subgraph Client["PsTerminal.exe — клієнт (WPF)"]
        UI["MainWindow<br/>вкладки і панелі"] --> TC["TerminalControl"]
        TC --> EMU["TerminalEmulator<br/>(Interpreter)"]
        TC --> CAN["TerminalCanvas<br/>(Strategy: курсор, фон)"]
        CMD["CommandRegistry<br/>(Command)"] --> UI
        THEME["ThemeFactory<br/>(Abstract Factory)"] --> CAN
        TC --> CONN["TerminalConnection"]
    end
    subgraph Server["PsTerminal.Server.exe — сервер"]
        LIS["TerminalServer"] --> CC["ClientConnection"]
        CC --> SC["SessionCommandFactory<br/>(Command)"]
        CC --> SES["TerminalSession<br/>(Bridge: абстракція)"]
        SES --> BE["IConsoleBackend<br/>(Bridge: реалізація)"]
        BE --> PTY["ConPTY"]
    end
    CONN <-- "іменований канал<br/>кадри протоколу" --> CC
    PTY <--> PS["powershell.exe / cmd.exe / *.exe"]
```

Шлях одного натискання клавіші:

```mermaid
sequenceDiagram
    participant K as Клавіатура
    participant W as MainWindow
    participant T as TerminalControl
    participant S as Сервер
    participant P as PowerShell (ConPTY)
    K->>W: PreviewKeyDown
    W->>W: CommandRegistry.TryExecute (гаряча клавіша?)
    W->>T: ні — KeyEncoder / TextInput
    T->>S: кадр Input (UTF-8)
    S->>P: InputCommand → запис у псевдоконсоль
    P-->>S: вивід з VT-послідовностями
    S-->>T: кадр Output
    T->>T: VtParser → вирази → TerminalEmulator
    T->>T: RequestRender → TerminalCanvas
```

## Патерни проєктування

### Client-Server

Інтерфейс (клієнт) і виконання процесів (сервер) розділено на два процеси. Вони спілкуються через іменований канал `PsTerminal.Server.v1.<користувач>`, доступний лише поточному користувачу (`PipeOptions.CurrentUserOnly`). Кожна панель терміналу — окреме з'єднання і окрема сесія на сервері. Mutex гарантує, що сервер працює в одному екземплярі.

- Протокол: [`MessageType.cs`](src/PsTerminal.Protocol/MessageType.cs), [`Frame.cs`](src/PsTerminal.Protocol/Frame.cs), [`FrameCodec.cs`](src/PsTerminal.Protocol/FrameCodec.cs), [`Messages.cs`](src/PsTerminal.Protocol/Messages.cs).
- Сервер: [`TerminalServer.cs`](src/PsTerminal.Server/TerminalServer.cs), [`ClientConnection.cs`](src/PsTerminal.Server/ClientConnection.cs), [`Program.cs`](src/PsTerminal.Server/Program.cs).
- Клієнт: [`ServerLauncher.cs`](src/PsTerminal.App/Connection/ServerLauncher.cs) (за потреби запускає сервер), [`TerminalConnection.cs`](src/PsTerminal.App/Connection/TerminalConnection.cs).

Формат кадру: `[1 байт — тип][4 байти — довжина, little-endian][дані]`.

| Тип | Напрям | Дані |
|---|---|---|
| `CreateSession` = 1 | клієнт → сервер | JSON `SessionRequest`: що запустити, тека, розмір, змінні середовища |
| `SessionCreated` = 2 | сервер → клієнт | JSON `SessionInfo`: id сесії, PID, бекенд |
| `Input` = 3 | клієнт → сервер | байти введення (UTF-8) |
| `Resize` = 4 | клієнт → сервер | стовпці, рядки |
| `Output` = 5 | сервер → клієнт | байти виводу з VT-послідовностями |
| `Exited` = 6 | сервер → клієнт | код виходу процесу |
| `Error` = 7 | сервер → клієнт | текст помилки |
| `Close` = 8 | клієнт → сервер | завершити сесію |

### Bridge

Абстракція «сесія терміналу» відокремлена від реалізації «консоль».

```mermaid
classDiagram
    class TerminalSession {
        <<abstract>>
        #IConsoleBackend Backend
        +Start()
        #BuildCommandLine()
        #BuildEnvironment()
    }
    class PowerShellSession
    class ExecutableSession
    class IConsoleBackend {
        <<interface>>
        +Start(ProcessStartSpec)
        +WriteInput(bytes)
        +Resize(cols, rows)
        +PumpOutputAsync()
    }
    class ConPtyBackend
    class RedirectedProcessBackend
    TerminalSession <|-- PowerShellSession
    TerminalSession <|-- ExecutableSession
    IConsoleBackend <|.. ConPtyBackend
    IConsoleBackend <|.. RedirectedProcessBackend
    TerminalSession o-- IConsoleBackend : міст
```

- Абстракція: [`TerminalSession`](src/PsTerminal.Server/Sessions/TerminalSession.cs). Уточнення: [`PowerShellSession`](src/PsTerminal.Server/Sessions/PowerShellSession.cs) (скрипт ініціалізації, кольори PSReadLine, звіт про поточну теку) і [`ExecutableSession`](src/PsTerminal.Server/Sessions/ExecutableSession.cs) (`.exe`, а `.bat`/`.cmd` через `cmd /c`).
- Реалізація: [`IConsoleBackend`](src/PsTerminal.Server/Backends/IConsoleBackend.cs). Конкретні реалізації:
  - [`ConPtyBackend`](src/PsTerminal.Server/Backends/ConPtyBackend.cs) — псевдоконсоль Windows;
  - [`RedirectedProcessBackend`](src/PsTerminal.Server/Backends/RedirectedProcessBackend.cs) — запасний варіант на перенаправлених потоках із власною дисципліною рядка.
- Будь-яку сесію можна поєднати з будь-яким бекендом. Їх поєднує [`SessionFactory`](src/PsTerminal.Server/Sessions/SessionFactory.cs).

### Command

**У клієнті.** Кожна дія користувача — окремий клас із назвою, гарячими клавішами, умовою доступності `CanExecute` і методом `Execute`. Таких команд понад 40: нова вкладка, розділити панель, копіювати, масштаб, налаштування тощо. Їх запускають три ініціатори через спільний [`CommandRegistry`](src/PsTerminal.App/Commands/TerminalCommands.cs), і жоден не знає, що саме робить команда:

- гарячі клавіші — `MainWindow.OnPreviewKeyDown`;
- меню «▾» і контекстне меню вкладки;
- [палітра команд](src/PsTerminal.App/Windows/CommandPaletteWindow.cs).

**На сервері.** Вхідні кадри перетворюються на об'єкти [`ISessionCommand`](src/PsTerminal.Server/Commands/SessionCommands.cs) (`InputCommand`, `ResizeCommand`, `CloseSessionCommand`) через `SessionCommandFactory`, а потім виконуються над сесією.

### Interpreter

Вивід консольних програм — це «мова» керуючих послідовностей VT100/xterm. Інтерпретатор розбирає її в кілька етапів:

1. [`VtParser`](src/PsTerminal.Core/Interpreter/VtParser.cs) — скінченний автомат за схемою Пола Вільямса. Ділить потік байтів на «речення»: друкований текст, керуючий символ, ESC-, CSI-, OSC- і DCS-послідовності. Коректно обробляє послідовності, розірвані між пакетами.
2. [`VtGrammar`](src/PsTerminal.Core/Interpreter/VtGrammar.cs) — граматика: зіставляє речення з виразом.
3. [`Expressions.cs`](src/PsTerminal.Core/Interpreter/Expressions.cs) і [`SgrExpression.cs`](src/PsTerminal.Core/Interpreter/SgrExpression.cs) — абстрактне синтаксичне дерево:
   - термінальні вирази: `PrintExpression`, `ControlExpression`, `CursorExpression`, `EraseExpression`, `ModeExpression`, `OscExpression`…;
   - нетермінальний `SgrExpression` складається з термів `ISgrTerm`: скинути, встановити або зняти атрибут, колір тексту чи фону.
4. Кожен вираз виконує `Interpret(context)`, де контекст — [`TerminalEmulator`](src/PsTerminal.Core/Terminal/TerminalEmulator.cs) з буфером екрана, курсором, режимами та історією.

### Abstract Factory

[`ITerminalThemeFactory`](src/PsTerminal.Core/Theming/ThemeFactories.cs) створює **узгоджене сімейство продуктів** однієї теми:

- `ColorPalette` — 16 ANSI-кольорів, фон, текст, курсор, виділення;
- `SyntaxColorScheme` — кольори синтаксису PowerShell;
- `ChromeStyle` — кольори вікна, вкладок і заголовка.

Конкретні фабрики: `CampbellThemeFactory`, `PowerShellClassicThemeFactory`, `OneHalfDarkThemeFactory`, `SolarizedDarkThemeFactory`, `SolarizedLightThemeFactory`, `KyivNightThemeFactory`. Клієнт ([`SettingsService.BuildTheme`](src/PsTerminal.App/Settings/SettingsService.cs)) працює лише з інтерфейсом фабрики, тому продукти різних тем не змішуються.

### Strategy

- [`ICursorStyleStrategy`](src/PsTerminal.App/Strategies/CursorStrategies.cs) малює курсор: `BarCursorStrategy`, `BlockCursorStrategy`, `UnderlineCursorStrategy`, `HollowBoxCursorStrategy`. Стратегію вибирають налаштування, а програма в терміналі може тимчасово підмінити її через послідовність DECSCUSR (`ESC [ n SP q`).
- [`IBackgroundStrategy`](src/PsTerminal.App/Strategies/BackgroundStrategies.cs) малює фон під текстом: `SolidBackgroundStrategy`, `GradientBackgroundStrategy`, `ImageBackgroundStrategy`.
- [`TerminalCanvas`](src/PsTerminal.App/TerminalView/TerminalCanvas.cs) і [`TerminalControl`](src/PsTerminal.App/TerminalView/TerminalControl.cs) не знають, яка стратегія активна. Вони лише викликають `Draw`/`Apply`.

## Як працюють кольори синтаксису

1. Клієнт записує escape-послідовності для кожної конструкції у `%LOCALAPPDATA%\PsTerminal\syntax-colors.json`. Запис атомарний: через тимчасовий файл.
2. Сервер запускає PowerShell зі скриптом ініціалізації (`-NoExit -EncodedCommand`) і передає шлях до файлу в змінній `PSTERMINAL_SYNTAX_FILE`.
3. Скрипт обгортає функцію `prompt`. Перед кожним запрошенням вона перевіряє дату зміни файлу і за потреби викликає `Set-PSReadLineOption -Colors`. Ваш власний `prompt` із профілю зберігається.
4. Той самий `prompt` повідомляє терміналу поточну теку (OSC 9;9). Тому «Дублювати вкладку» і розділення панелі відкривають нову сесію в тій самій теці.

## Налаштування

Налаштування зберігаються у файлі `%APPDATA%\PsTerminal\settings.json`, редагувати їх зручно у вікні налаштувань (Ctrl+,). Приклад:

```json
{
  "theme": "KyivNight",
  "fontFamily": "Cascadia Mono",
  "fontSize": 13,
  "cursorStyle": "Bar",
  "background": { "kind": "Gradient", "gradientColor": "#1B2A4A", "gradientAngle": 90 },
  "syntaxColors": { "Command": "#FFD500", "Comment": "#6A9955" },
  "initialColumns": 120,
  "initialRows": 30,
  "defaultProfile": "powershell",
  "scrollbackLines": 9000,
  "closeOnExit": "Graceful"
}
```

![Налаштування кольорів синтаксису](docs/settings.png)

## Гарячі клавіші

| Дія | Клавіші |
|---|---|
| Нова вкладка / з профілем N | Ctrl+Shift+T / Ctrl+Shift+1…9 |
| Дублювати вкладку | Ctrl+Shift+D |
| Запустити файл | Ctrl+Shift+O |
| Нове вікно | Ctrl+Shift+N |
| Закрити панель / вкладку | Ctrl+Shift+W / Ctrl+F4 |
| Наступна / попередня вкладка | Ctrl+Tab / Ctrl+Shift+Tab |
| Перейти до вкладки 1…9 | Ctrl+Alt+1…9 |
| Розділити праворуч / вниз / автоматично | Alt+Shift+= / Alt+Shift+- / Alt+Shift+D |
| Перейти до сусідньої панелі | Alt+стрілки |
| Копіювати | Ctrl+Shift+C, Ctrl+Insert, Ctrl+C (якщо є виділення) |
| Вставити | Ctrl+Shift+V, Shift+Insert, Ctrl+V |
| Виділити все | Ctrl+Shift+A |
| Пошук у виводі | Ctrl+Shift+F |
| Очистити історію прокрутки | Ctrl+Shift+K |
| Прокрутка на рядок / сторінку | Ctrl+Shift+↑↓ / Shift+PgUp, PgDn |
| На початок / в кінець історії | Ctrl+Shift+Home / End |
| Масштаб шрифту | Ctrl+= / Ctrl+- / Ctrl+0, Ctrl+колесо |
| Налаштування | Ctrl+, |
| Палітра команд | Ctrl+Shift+P |
| Повний екран | F11, Alt+Enter |

Закрити вкладку можна також середньою кнопкою миші на її заголовку. Права кнопка на заголовку відкриває меню вкладки.

## Тести

```powershell
dotnet test PsTerminal.sln
```

22 тести перевіряють:

- інтерпретатор: розбір послідовностей, кольори, перенесення рядків, історію, альтернативний екран, широкі символи, кирилицю, області прокрутки, пошук;
- протокол: кадри в обидва боки, фабрику серверних команд, екранування командного рядка;
- сервер: запускається в процесі тесту і виконує `cmd /c echo` через ConPTY та через канали, а також інтерактивний PowerShell — обчислює вираз і повертає код виходу.

## Журнали

- `%LOCALAPPDATA%\PsTerminal\server.log` — журнал сервера: сесії, PID, коди виходу, помилки.
- `%LOCALAPPDATA%\PsTerminal\client-errors.log` — необроблені винятки клієнта.
