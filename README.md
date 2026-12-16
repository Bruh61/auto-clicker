# Advanced Auto Clicker

Präziser Auto Clicker für Windows 10/11 (x64) mit moderner, dunkler Oberfläche, gemessener Live-Klickrate, Hintergrund-Klicks in einzelne Fenster, globalen Hotkeys und Profilen.

C# · .NET 10 · WPF/MVVM · keine externen NuGet-Pakete in der App

## Funktionen

### Click Engine

- Acht Geschwindigkeitsstufen:

  | Stufe | CPS |
  | --- | --- |
  | Beginner | 1–5 |
  | Normal | 5–15 |
  | Fast | 15–30 |
  | Extreme | 30–60 |
  | Ultra | 60–100 |
  | Insane | 100–250 |
  | Maximum | 250–500 |
  | Custom | frei, als CPS oder als Intervall in ms/µs |

- Benutzerdefinierte Obergrenze (Max-CPS) als Sicherheitsdeckel.
- Linke, rechte oder mittlere Maustaste.
- Umschalt- und Halten-Modus: klickt, solange der Hotkey gedrückt ist.
- Einstellbare Klickdauer zwischen Drücken und Loslassen.
- Klicklimit oder unbegrenzt, automatischer Stopp nach Laufzeit, Startverzögerung mit Countdown.
- Zufällige Intervalle (± %, mittlere Rate bleibt erhalten).
- **Gemessene statt behauptete Rate:** Das Dashboard zeigt die tatsächlich erreichten Klicks pro Sekunde, Spitze, Verlauf der letzten 30 s und die Kosten pro Klick.

### Window Mode – Klicks direkt in ein Fenster, der echte Mauszeiger bleibt frei

- Fensterliste mit Suche: Prozess, PID, Klasse, Handle, Position, Größe und Erreichbarkeit.
- Ziel und Klickpunkt per Mausklick auf den Bildschirm wählen (Rechtsklick oder Esc bricht ab) oder Koordinaten eingeben.
- Vier Zustellmethoden: PostMessage, SendMessage und UI Automation im Hintergrund sowie **Echte Maus am Klickpunkt**. Mit **Testklick** lässt sich prüfen, ob das Ziel reagiert.
- **Echte Maus am Klickpunkt:** Vor jedem Klick wird geprüft, ob der Mauszeiger auf dem gewählten Punkt im Fenster steht. Steht er woanders, wird er automatisch dorthin gesetzt, dann wird wie mit der echten Maus geklickt. Der Punkt folgt dem Fenster beim Verschieben. Ist er verdeckt oder das Fenster minimiert, wird der Klick ausgelassen statt an einer falschen Stelle ausgeführt. Die Maus ist dabei nicht frei.
- **Farbprüfung** (bei „Echte Maus am Klickpunkt“): Geklickt wird nur, wenn am Klickpunkt die gespeicherte Farbe zu sehen ist, zum Beispiel ein Knopf, der erst am Ende einer Runde erscheint.
- **Klickfolge:** Bis zu 50 Positionen im Zielfenster werden nacheinander geklickt, danach beginnt die Folge von vorn. Pro Schritt lassen sich ein Name, die Position (eingeben oder per Mausklick wählen) und eine Wartezeit danach einstellen, bei „Echte Maus“ auch eine eigene Farbe. Ein Schritt mit Farbe wartet, bis die Farbe passt. Bei aktiver Folge hängt **F8** einen Schritt an der Mausposition an. Die Folge wird in Profilen mitgespeichert.
- Folgt Fensterverschiebung und -größe, optional mit proportionaler Skalierung des Klickpunkts.
- Erkennt geschlossene und hängende Fenster: Hängt das Ziel, pausiert die Engine, ist es geschlossen, stoppt sie. Nach einem Neustart wird das Ziel automatisch wiedergefunden.

### Global Mode

- Klickt am Mauszeiger oder an einer festen Position.
- Fail-Safe stoppt, wenn die Maus von der festen Position wegbewegt wird.
- Klicks auf die eigenen Fenster des Programms werden übersprungen.

### Stabilität

- Eigener Klick-Thread mit hochauflösendem Timer und absoluter Zeitachse (kein Drift, keine Nachhol-Salven).
- Watchdog, Lastschutz (drosselt und pausiert bei Systemüberlast), Fehlerzähler, Not-Stopp.
- Eine gedrückte Maustaste wird beim Stoppen immer losgelassen.
- Bei unerwarteten Programmfehlern wird die Engine sofort gestoppt.

### Komfort

- Globale Hotkeys: F6 Start/Stopp, F7 Not-Stopp, F8 Position übernehmen. Alle frei belegbar, Konflikte werden angezeigt.
- Profile speichern, laden, überschreiben, importieren und exportieren.
- Letzte Einstellungen und Fensterposition werden wiederhergestellt.
- Infobereich (Tray) mit Menü und Status-Tooltip; optional minimiert starten bzw. beim Schließen in den Tray.
- Oberfläche auf Deutsch und Englisch, live umschaltbar; dunkles Design.
- Nur eine Instanz: Ein zweiter Start holt das laufende Fenster nach vorne.

## Download und Start

| Variante | Inhalt | Voraussetzung |
| --- | --- | --- |
| `AdvancedAutoClicker-<version>-portable-win-x64.zip` | eine einzelne `AdvancedAutoClicker.exe` und `portable.txt` | keine – .NET ist eingebettet |
| `artifacts/release` | framework-abhängiger Build | [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0) |
| `AdvancedAutoClicker-<version>-setup-win-x64.exe` | Installer (optional, benötigt Inno Setup zum Bauen) | keine |

Die portable Version entpacken und `AdvancedAutoClicker.exe` starten. Visual Studio wird nicht benötigt.

**Datenablage:** Liegt `portable.txt` neben der exe, landen Einstellungen, Profile und Logs im Unterordner `Data`. Sonst liegen sie unter `%APPDATA%\AdvancedAutoClicker`.

## Direkt aus dem Repository starten

Doppelklick auf **`Start-AutoClicker.cmd`** im Hauptordner. Alternativ in PowerShell:

```powershell
.\Start-AutoClicker.cmd          # baut bei Bedarf (Release) und startet
.\build\start.ps1 -NoBuild       # startet den zuletzt gebauten Stand ohne Build
```

Das Skript benötigt das .NET 10 SDK. Fehlt es, startet es stattdessen die portable Version aus `artifacts\portable`, falls vorhanden.

## Schnellstart

1. **Click Engine:** Stufe und Rate wählen, Maustaste und Modus festlegen.
2. **Global Mode:** Maus an die gewünschte Stelle bewegen und **F6** drücken. Erneut **F6** oder **F7** stoppt.
3. **Window Mode:** Auf der Seite *Window Mode* „Ziel & Position wählen“ klicken, dann im Zielfenster auf die gewünschte Stelle klicken. Mit *Testklick* prüfen, ob das Programm reagiert, dann starten.

Window Mode funktioniert nicht mit jeder Anwendung, insbesondere nicht mit den meisten Spielen. Details stehen in [docs/LIMITATIONS.md](docs/LIMITATIONS.md).

## Selbst bauen

Voraussetzungen: .NET 10 SDK (oder Visual Studio 2026 mit „.NET-Desktopentwicklung“), Windows 10/11 x64.

```powershell
# Debug-Build und Tests
dotnet build AdvancedAutoClicker.slnx
dotnet test AdvancedAutoClicker.slnx

# Release, Tests, framework-abhängiger und portabler Build, ZIP und – falls Inno Setup 6 installiert ist – Installer
powershell -ExecutionPolicy Bypass -File build\publish.ps1
```

Die Ergebnisse liegen in `artifacts/`. In Visual Studio `AdvancedAutoClicker.slnx` öffnen und `AutoClicker.App` als Startprojekt wählen.

Der Hotkey-Test sendet ein echtes F24 per `SendInput`. Ist das Vordergrundfenster ein Administrator-Programm oder schluckt ein anderes Programm Tastatureingaben, verwirft Windows die Eingabe. Der Test meldet das dann als `SKIPPED` mit Begründung statt als Fehler. Die Begründung steht in der detaillierten Ausgabe (`--logger "console;verbosity=detailed"`).

Optionale Tests, die echte Klicks mit der Systemmaus ausführen (bewegen den Mauszeiger kurz):

```powershell
$env:AUTOCLICKER_INTERACTIVE_TESTS = "1"; dotnet test tests\AutoClicker.WindowsIntegration.Tests
```

## Architektur

```text
src/
  AutoClicker.Core                 Engine, Scheduler, Lastschutz, CPS-Messung, Einstellungsmodell (plattformunabhängig, keine UI)
  AutoClicker.WindowsIntegration   Win32/P-Invoke: SendInput, Fensternachrichten, UI Automation, Timer, Hotkeys, Tray, Fenster-Erkennung
  AutoClicker.Infrastructure       JSON-Einstellungen und Profile (atomar gespeichert), strukturiertes Logging (JSON Lines)
  AutoClicker.App                  WPF: Views, ViewModels, Services, Themes, Lokalisierung
tests/
  AutoClicker.Core.Tests                  Unit-Tests für Engine, Scheduler, Lastschutz, Messung, Einstellungen, Profile
  AutoClicker.WindowsIntegration.Tests    Integrationstests gegen echte Win32-Testfenster
```

- Die Engine kennt nur die Schnittstellen `IInputProvider`, `IIntervalWaiterFactory` und `ILoadSource`. Eingabewege und Timer sind austauschbar, die Tests nutzen Fakes.
- Jeder Lauf hat einen eigenen Thread, eine `CancellationTokenSource` und einen Watchdog. Die UI fragt den Zustand per Snapshot ab und wird nie blockiert.
- Logs: `logs/app-JJJJMMTT.log` im Datenordner, 14 Tage aufbewahrt.

## Lizenz und Hinweis

Simulierte Eingaben können gegen die Nutzungsbedingungen von Spielen und Online-Diensten verstoßen. Die Verwendung erfolgt auf eigene Verantwortung.
