# Technische Einschränkungen

Dieses Dokument beschreibt ehrlich, was Advanced Auto Clicker **nicht** leisten kann und warum. Die meisten Grenzen sind keine Programmfehler, sondern ergeben sich aus der Funktionsweise von Windows und der Zielanwendungen.

## 1. Window Mode (Klicks im Hintergrund)

Window Mode klickt in ein bestimmtes Fenster, ohne den echten Mauszeiger zu bewegen. Dafür gibt es unter Windows keine offizielle Schnittstelle, die mit jeder Anwendung funktioniert. Das Programm bietet vier Zustellmethoden an. Die ersten drei arbeiten im Hintergrund, die vierte nutzt die echte Maus:

| Methode | Technik | Funktioniert gut mit | Funktioniert nicht oder nur eingeschränkt mit |
| --- | --- | --- | --- |
| Fensternachrichten (asynchron) | `PostMessage` mit `WM_MOUSEMOVE` / `WM_xBUTTONDOWN` / `WM_xBUTTONUP` an das tiefste Kindfenster unter dem Klickpunkt | Klassische Win32-, WinForms-, MFC- und Delphi-Programme, viele Tools und Editoren | Spiele, DirectX/OpenGL/Vulkan, Raw-Input-Anwendungen, viele Chromium-/Electron-Apps, UWP |
| Fensternachrichten (synchron) | `SendMessageTimeout` (wartet, bis das Ziel die Nachricht verarbeitet hat) | Wie oben, mit Rückmeldung bei hängenden Zielen | Wie oben; bei hohen Raten durch das Ziel gebremst |
| UI Automation | `InvokePattern`, `TogglePattern`, `SelectionItemPattern`, `ExpandCollapsePattern` auf dem Element unter dem Klickpunkt | Schaltflächen, Kontrollkästchen und Listeneinträge in WPF, WinForms, Win32, UWP und teils Browsern | Alles ohne Automation-Element (Spielflächen, Canvas, Zeichenflächen); nur linke Maustaste; kein „Halten“ |
| Echte Maus am Klickpunkt | Zeiger vor jedem Klick auf den Punkt im Fenster setzen, dann `SendInput` | Alles, was auch auf die physische Maus reagiert | Nicht im Hintergrund: die Maus ist belegt, der Punkt muss sichtbar sein (verdeckt oder minimiert = Klick wird ausgelassen); Ziele mit Administratorrechten (UIPI) |

Wichtige Punkte:

- **Spiele, DirectX und Raw Input:** Viele Spiele lesen die Maus über Raw Input, DirectInput oder per Abfrage des Hardware-Zustands (`GetAsyncKeyState`, `GetCursorPos`). Fensternachrichten erreichen diese Eingabepfade nicht. Ein Klick per Window Mode kommt dort schlicht nicht an. **Das ist mit Bordmitteln nicht umgehbar.** Für solche Programme bleibt nur der Global Mode.
- **Anti-Cheat:** Spiele mit Anti-Cheat-Systemen können simulierte Eingaben erkennen und ignorieren oder sanktionieren. Die Nutzung erfolgt auf eigene Verantwortung. Beachte die Nutzungsbedingungen der jeweiligen Software.
- **Chromium/Electron (Chrome, Edge, Discord, VS Code …):** Diese Apps zeichnen ihre Oberfläche selbst und werten Nachrichten oft nur aus, wenn das Fenster aktiv ist. Ergebnisse sind uneinheitlich. Bitte immer den **Testklick** verwenden.
- **Fokus- und Hover-Logik:** Manche Programme reagieren nur auf Klicks, wenn sie vorher einen Hover-Zustand oder den Fokus hatten. Die Option „Mausbewegung mitsenden“ hilft in einigen Fällen, garantiert aber nichts.
- **Hold-Dauer:** Bei `PostMessage` bestimmt die Zielanwendung, wann sie Nachrichten verarbeitet. Eine eingestellte Klickdauer ist dort nur der Abstand zwischen dem Senden von Down und Up.
- **Minimierte Fenster:** Viele Programme zeichnen und verarbeiten nicht, solange sie minimiert sind. Der Status zeigt „minimiert“ an. Klicks werden trotzdem gesendet, wirken aber eventuell nicht.
- **Klickfolge:** Alle Schritte nutzen dieselbe Zustellmethode und dasselbe Zielfenster. Ein Schritt gilt erst als erledigt, wenn sein Klick ausgeführt wurde. Wird er ausgelassen (verdeckt, minimiert, Farbe passt nicht), bleibt die Folge bei diesem Schritt stehen und versucht es im nächsten Intervall erneut. Die Klickrate zählt alle Schritte zusammen; die Wartezeit eines Schritts kommt zum Intervall hinzu. Klick- und Zeitlimit gelten für die ganze Folge.

## 2. Rechte (UIPI)

Windows verhindert, dass ein Programm mit normalen Rechten Eingaben an ein Programm mit **Administratorrechten** sendet (User Interface Privilege Isolation). Das betrifft Fensternachrichten, UI Automation **und** `SendInput`.

- Läuft das Ziel als Administrator, meldet das Programm „Zugriff verweigert“ und stoppt.
- Abhilfe: Advanced Auto Clicker ebenfalls als Administrator starten (Rechtsklick → „Als Administrator ausführen“).
- Auf den Anmeldebildschirm, UAC-Dialoge und den gesicherten Desktop kann grundsätzlich nicht geklickt werden.

## 3. Global Mode

- Global Mode nutzt `SendInput` und damit den **echten Mauszeiger**. Während des Klickens kann die Maus nicht unabhängig benutzt werden. Bewegst du sie, klickt das Programm an der neuen Stelle.
- Mit fester Position springt der Zeiger vor jedem Klick zurück. Die Fail-Safe-Option stoppt die Engine, sobald du die Maus deutlich (24 px) von der festen Position wegbewegst.
- Standardmäßig werden Klicks auf die eigenen Fenster des Programms übersprungen, damit es sich nicht selbst bedient. Stoppen per Hotkey (F6 / Not-Stopp F7) ist immer möglich.
- Simulierte Eingaben werden von Windows mit dem Flag `LLMHF_INJECTED` markiert. Software kann daran erkennen, dass ein Klick nicht von echter Hardware stammt.

## 4. Klickrate und Zeitgenauigkeit

- **CPS-Werte sind Zielwerte.** Die tatsächliche Rate wird live gemessen (gleitendes 1-Sekunden-Fenster) und auf dem Dashboard angezeigt. Sie kann darunter liegen.
- Windows ist kein Echtzeitbetriebssystem. Der Scheduler, Energiesparpläne, Virenscanner und die Last anderer Programme verursachen Abweichungen im Bereich von Mikro- bis Millisekunden.
- Die Engine nutzt einen hochauflösenden Waitable Timer (`CREATE_WAITABLE_TIMER_HIGH_RESOLUTION`, ab Windows 10 1803) plus optional kurzes aktives Warten. Gibt es den Timer nicht, wird auf `timeBeginPeriod(1)` zurückgegriffen. Wacht der Timer wiederholt zu spät auf, vergrößert die Engine die aktive Wartezeit automatisch (bis 1 ms). Die Präzisionsstufe „Präzise“ erhöht die Gleichmäßigkeit, kostet aber messbar mehr CPU.
- Die Zeitplanung hält eine absolute Zeitachse ein, damit kein Drift entsteht. Verspätungen werden bis maximal zwei Intervalle bzw. 50 ms aufgeholt. Größere Rückstände werden **nicht** als Klick-Salve nachgeholt, sondern verworfen (Anzeige „ausgelassen“).
- Oberhalb von ungefähr 500–1000 CPS begrenzen das Ziel und Windows selbst. Viele Programme verarbeiten so viele Nachrichten nicht. Die Engine erkennt einen Rückstau (`Backpressure`), drosselt und zeigt das an.
- Sehr hohe Raten im Global Mode belasten das gesamte Eingabesystem und können andere Programme verlangsamen.
- Bei Zufallsintervallen bleibt die **mittlere** Rate gleich, einzelne Abstände streuen um ± den eingestellten Prozentsatz.

## 5. Lastschutz

- Die Engine misst die Systemlast etwa einmal pro Sekunde. Ab der eingestellten Schwelle (Standard 90 %) drosselt sie schrittweise, bei anhaltender Überlast pausiert sie. Das schützt vor einem „festgefahrenen“ System, kann aber bei ohnehin hoher Hintergrundlast die erreichte Rate senken. Der Schutz lässt sich in den Einstellungen abschalten.
- Reagiert das Zielfenster nicht (hängt), pausiert die Engine. Nach der eingestellten Zeit (Standard 10 s) stoppt sie.
- Nach zu vielen Fehlern in Folge (Standard 25) stoppt die Engine.
- Hängt ein einzelner Klickaufruf zu lange, erkennt der Watchdog das und stoppt die Engine.

## 6. Hotkeys

- Hotkeys werden systemweit mit `RegisterHotKey` registriert. Ist eine Kombination bereits von einem anderen Programm belegt, zeigt die Einstellungsseite „Von anderem Programm belegt“. Dann eine andere Taste wählen.
- Hotkeys sind Tastaturkürzel. Maustasten (z. B. Seitentasten) können nicht als Hotkey belegt werden.
- Der Halten-Modus („klicken, solange die Taste gedrückt ist“) funktioniert daher nur mit Tastatur-Hotkeys. Das Loslassen wird per Tastenzustand alle 10 ms abgefragt.
- In Vollbild-Spielen mit exklusivem Eingabe-Zugriff kommen Hotkeys eventuell nicht an.
- Läuft ein Programm im Vordergrund als Administrator und Advanced Auto Clicker nicht, funktionieren die Hotkeys trotzdem, die Klicks aber nicht (siehe UIPI).

## 7. Zielfenster wiederfinden

- Nach einem Neustart wird das Ziel anhand von Prozessname, Fensterklasse und Titel wiedergefunden. Ändert die Anwendung ihren Titel laufend (z. B. Browser-Tabs) oder gibt es mehrere gleichartige Fenster, kann ein anderes Fenster gewählt werden. In diesem Fall das Ziel neu auswählen.
- Koordinaten sind Client-Pixel des Zielfensters. Mit „Mit Fenstergröße skalieren“ wird der Punkt bei Größenänderung proportional verschoben. Bei Anwendungen, deren Layout sich nicht proportional ändert, trifft der Klick dann eventuell ein anderes Element.

## 8. DPI und mehrere Monitore

Das Programm ist PerMonitorV2-DPI-aware und rechnet intern in physischen Pixeln. Ältere, nicht DPI-fähige Anwendungen werden von Windows bei Skalierungen über 100 % hochskaliert. Sie rechnen intern in logischen Pixeln. Weil Windows die Koordinaten in direkt gesendeten Fensternachrichten nicht umrechnet, kann der Klickpunkt im Window Mode bei solchen Programmen versetzt sein. Abhilfe: Koordinaten mit dem Testklick anpassen oder in den Kompatibilitätseinstellungen der Zielanwendung „Hohe DPI-Skalierung überschreiben → Anwendung“ setzen. Global Mode ist davon nicht betroffen.

## 9. Sonstiges

- Nur Windows 10 (ab 1809) und Windows 11, nur x64.
- Ohne Codesignatur zeigt Windows SmartScreen beim ersten Start eventuell eine Warnung.
- Manche Antivirenprogramme stufen Auto-Clicker generell als „potenziell unerwünscht“ ein, weil sie Eingaben simulieren und globale Hooks nutzen. Der Low-Level-Maus-Hook ist nur während der Positionsauswahl aktiv.
