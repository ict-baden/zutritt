# Änderungen

Alle wichtigen Änderungen an Zutritt. Format nach [Keep a Changelog](https://keepachangelog.com/de/1.1.0/), Versionen nach [Semantic Versioning](https://semver.org/lang/de/).

Jeder Versionsabschnitt endet mit „English“: Das ist der Text des Releases auf GitHub (`.github/scripts/release-notes.ps1`).

## [Unveröffentlicht]

## [1.1.1] – 2026-12-24

Ein stilles Update startet den Rechner nicht mehr von selbst neu. Sonst entspricht diese Version 1.1.0.

### Behoben
- **MSI: Eine stille Installation startet den Rechner nie von selbst neu.** Hielt bei `msiexec … /qn` etwas eine Datei von Zutritt offen, startete Windows Installer den Rechner sofort und ungefragt neu. Das Paket unterdrückt das jetzt und meldet den Exitcode 3010 (erfolgreich, Neustart nötig). Bis 1.1.0 braucht es dafür `/norestart`, auch beim Deinstallieren.

### English

A silent update no longer restarts the computer by itself. Otherwise this version is the same as 1.1.0.

#### Fixed
- **MSI: a silent installation never restarts the computer by itself.** When something kept a file of Zutritt open during `msiexec … /qn`, Windows Installer restarted the computer at once, without asking. The package now suppresses that and returns exit code 3010 (successful, restart required). Versions up to 1.1.0 need `/norestart` for the same effect, also when uninstalling.

## [1.1.0] – 2026-12-24

Läufe löschen und begrenzen, die Datenbank einer geplanten Aufgabe im Fenster öffnen, Einstellungen früherer Läufe übernehmen – dazu Korrekturen an Bewertung und Vergleich. **Der erste Lauf nach dem Update kann andere Befunde und einen höheren Exitcode ergeben, ohne dass sich auf den Servern etwas geändert hat**; die Einträge unter „Behoben“ sagen, wo. Datenbankformat, Befehle, Optionen und geplante Aufgaben bleiben verträglich.

### Neu
- **Befehlszeile:** `loeschen <id> [<id> …]` (englisch `delete`) löscht gespeicherte Läufe endgültig, auch in der Datenbank eines anderen Kontos (`--db`). Bisher ging das nur im Fenster, das die Läufe einer geplanten Aufgabe unter einem Dienstkonto gar nicht zeigt. Es gibt keine Rückfrage; ist eine der Nummern unbekannt, wird nichts gelöscht (Exitcode 3).
- **Befehlszeile:** `scan … --behalten N` (englisch `--keep`) behält nach dem Scan nur die neuesten N Läufe mit denselben Zielen und löscht die älteren endgültig. Geplante Läufe sammeln so nicht mehr unbegrenzt Namen und Zugriffsrechte. Ohne die Option bleibt alles stehen. Nach einem Lauf mit Exitcode 3 wird nichts gelöscht, und frühere Läufe, die kein Ziel prüfen konnten, zählen nicht mit.
- **Fenster mit einer anderen Datenbank:** `Zutritt.exe --db <pfad>` oder Seite *Info* › *Andere Datenbank öffnen …* (zweites Fenster). Damit lassen sich die Läufe einer geplanten Aufgabe unter einem Dienstkonto mit Ordnerbaum, Personen und Vergleich ansehen; bisher gab es dafür nur `liste` und `bericht`. Der Dateiname steht im Fenstertitel. Fehlt die Datei, sagt das Fenster es und legt nichts an.
- **Einstellungen eines früheren Laufs übernehmen:** *Einstellungen übernehmen* über der Liste der Läufe und *Einstellungen des geladenen Laufs übernehmen* über dem Formular füllen Ziele und Optionen für einen neuen Scan aus; gestartet wird weiter mit *Scan starten*. Beim Programmstart stehen dort schon die Einstellungen des neuesten Laufs. Bisher musste man sie jedes Mal neu eingeben, und ein vergessenes Ziel oder eine andere Option ließ den Vergleich ausfallen oder nur teilweise zu.

### Behoben
- **Gelöschte Läufe** blieben lesbar in der Datenbank stehen: *Lauf löschen* entfernte den Lauf, aber Namen, Pfade und Rechte daraus fanden sich weiter in `zutritt.db` und `zutritt.db-wal`, bis die Stelle zufällig überschrieben wurde. Zutritt überschreibt sie jetzt, schreibt die Datei danach neu und leert die `-wal`-Datei; damit verschwinden beim nächsten Löschen auch die Reste früher gelöschter Läufe. Bei einer großen Datenbank dauert das Löschen dadurch einen Moment länger. Sicherungen der Datei sind nicht betroffen (`docs/data-and-privacy.md`, „Deleting runs“).
- **Ordner mit lesbaren Rechten, aber nicht auflistbarem Inhalt** zählten als ganz ungeprüft: Ein gelesenes „Jeder: Ändern“ ergab keinen Befund, und auf den Seiten *Ordner* und *Personen* fehlte der Zugriff. Befunde, effektive Rechte, Vergleich und Berichte werten solche Ordner jetzt aus; ZT09 bleibt und sagt, dass darunter etwas fehlen kann. Dasselbe gilt für Ordner mit einem unbekannten Eintragstyp: Ihre übrigen Einträge zählen. Läufe über solche Ordner können dadurch neue Befunde und einen höheren Exitcode ergeben.
- **Löschrecht ohne Schreibrecht** erschien als weniger, als es ist: „Lesen und Löschen“ für *Jeder* galt als „Lesen“ (ZT02, Mittel), reines Löschrecht als „Kein Zugriff“. Beides zählt jetzt als „Ändern“; für eine breite Gruppe ist es ZT01 (Hoch) mit dem Hinweis „darf hier löschen“. Dasselbe gilt, wo „Ändern“ erlaubt und nur „Schreiben“ verweigert ist: Löschen bleibt dann möglich. Ein solcher Eintrag selbst nennt seine Einzelrechte („Lesen, Löschen“). Der Exitcode kann dadurch von 1 auf 2 steigen, und im ersten Vergleich mit einem älteren Lauf ist ZT01 neu und ZT02 behoben, ohne dass sich an den Rechten etwas geändert hat.
- **Ordner mit eigenen Rechten:** Übersicht, Befehlszeile und Berichte nannten für denselben Lauf verschiedene Zahlen (in der Demo 42 und 44), weil Befehlszeile und Berichte nicht lesbare Ordner mitzählten, die Befehlszeile auch Dateien. Jetzt zählen überall die Ordner mit gelesenen, eigenen Rechten. Was nur wegen eines Lesefehlers im Ergebnis steht (Rechte nicht lesbar oder bloß geerbt), zählt nicht mit; das PDF nennt es daneben. Auch der Vergleich meldet solche Ordner, die nur erben, nicht mehr als „Eigene Rechte neu“ oder „entfallen“.
- **Schreibrecht ohne Leserecht** (etwa ein Eingangsordner, in den man nur ablegen darf) erschien über eine Freigabe mit „Lesen“ als „Lesen“. Die Freigabe lässt das Schreiben aber nicht durch, und Lesen erlaubt der Ordner nicht: Dort steht jetzt „Kein Zugriff“ oder, wenn Attribute oder Berechtigungen lesbar sind, „Auflisten“. Für reines Löschrecht gilt dasselbe.
- **Mehrere Freigaben über demselben lokalen Ordner** (auf ihm selbst oder auf einem Ordner darüber): Gewertet wurde nur eine davon. Lag neben „Daten“ (Jeder: Ändern) eine Freigabe „DatenAdmin“ (nur Administratoren), erschienen Mitarbeitende ohne Zugriff, obwohl sie über „Daten“ schreiben durften. Jetzt gilt je Person die höchste Stufe über alle Freigaben; ist eine davon nicht lesbar, zählt NTFS allein. Seite *Ordner* und Berichte nennen alle Freigaben. Betroffen waren nur lokale Ziele (Ordner und „.“), nicht UNC-Pfade. Im ersten Vergleich mit einem älteren Lauf über einen lokalen Ordner kann solcher Zugriff als neu erscheinen, weil der ältere Lauf nur eine Freigabe gespeichert hat.
- **Junctions, symbolische Links und als Ordner eingehängte Volumes** ließ der Scan ohne ein Wort aus: Lagen hinter `D:\Daten\Volume2` offene Ordner, stand davon nichts im Ergebnis, entgegen der Doku. Verfolgt werden sie weiterhin nicht, aber der Lauf nennt sie jetzt als nicht geprüft (ZT09, Info; bis zu zehn je Ziel einzeln, den Rest als Zahl), auch im Vergleich. Zum Prüfen das Volume als eigenes Ziel angeben. Die gesperrten Kompatibilitäts-Verknüpfungen von Windows bleiben ungenannt.
- **DFS:** Bei einem Ziel unter `\\domäne\namensraum\…` fragte Zutritt für VORDEFINIERT-Gruppen und lokale Konten neben dem Server der Zielfreigabe auch den Domänencontroller hinter dem Domänennamen. Dessen Mitglieder von *Administratoren* oder *Benutzer* erschienen dadurch mit Zugriff auf Ordner, die auf dem Dateiserver liegen. Jetzt zählt nur der Server, auf dem die Ordner liegen.
- **Konten vertrauter Domänen** galten als verwaist (ZT04), wenn ihre Domäne beim Scan nur nicht antwortete – mit der Empfehlung, den Eintrag zu entfernen. Auf Rechnern in einer Domäne gilt ein Konto einer anderen Domäne jetzt nur noch dann als verwaist, wenn sich im selben Lauf ein anderes Konto derselben Domäne auflösen ließ. Sonst bleibt es „Unbekannt“, mit einem Hinweis je Domäne (ZT09). Läufe mit Altlasten aus aufgelösten Domänen melden dadurch weniger ZT04. Eine echte stumme Vertrauensstellung ist nicht nachgestellt, geprüft ist gegen Attrappen.
- **Active Directory:** Ein einziges Mitglied aus einer vertrauten Domäne, das dort gelöscht oder gerade nicht erreichbar war, machte die ganze Gruppe unlesbar; nach drei solchen Gruppen galt das eigene AD für fünf Minuten als nicht erreichbar. Zutritt liest die Mitglieder dann direkt aus der eigenen Domäne, und nur noch deren Fehler zählen als Ausfall. Der Rückfall ist ohne echte Vertrauensstellung nur in Teilen geprüft (Zerlegen der Antwort, Zählung der Fehler).
- **Vergleich:** Was der neuere Lauf gar nicht prüfen konnte, galt als „Behoben“ oder „Entfallen“ – war der Server aus, waren auf einen Schlag alle Befunde behoben. Solche Befunde und Ordner zählen jetzt als „Nicht geprüft“: wenn Ziel, Freigabeliste, Ordner oder Freigabe-Rechte nicht lesbar waren, der Pfad nicht unter den Zielen des neueren Laufs liegt oder der Eintrag noch dasteht und nur das Konto nicht mehr zuzuordnen war. Seite *Vergleich* und Befehlszeile nennen die Anzahl, Excel und PDF jeden einzeln. Neue Befunde bleiben neu; ein Hinweis sagt, wie viele davon liegen, wo der ältere Lauf nichts prüfen konnte.
- **Vergleich:** Nach einem Lauf, der gar nichts prüfen konnte (Server aus), verglich Zutritt den nächsten mit diesem leeren Lauf, und alle Befunde waren „neu“. Jetzt zählt der letzte Lauf, der etwas geprüft hat; den leeren nimmt Zutritt nur, wenn es keinen anderen gibt.
- **Vergleich:** Waren die Mitglieder einer Gruppe nur in einem der beiden Läufe vollständig lesbar, sah es aus, als hätten die Mitglieder ihren Zugriff verloren oder gerade bekommen. Rechte über solche Gruppen werden nicht mehr verglichen; ein Hinweis nennt ihre Zahl. Ein zweiter Hinweis nennt die Gruppen, deren Mitglieder in keinem der Läufe vollständig lesbar waren, etwa *Administratoren* mehrerer Server, von denen einer seine Konten nicht hergibt: Dort vergleicht Zutritt wie bisher die gelesenen Mitglieder und nennt jetzt auch, wer dazugekommen oder weggefallen ist.
- **Vergleich:** Bekam ein Ordner, der bisher nur erbte, eigene Einträge, nannte der Vergleich nur den Pfad, nicht die Einträge. Hatte die berechtigte Gruppe keine lesbaren Mitglieder, meldete die Befehlszeile lauter Nullen. Neue und weggefallene eigene Einträge stehen jetzt dabei, bei neu unterbrochener Vererbung auch die geerbten, die nicht mehr gelten; die Befehlszeile zählt zusätzlich Ordner mit neuen oder entfallenen eigenen Rechten, die *Übersicht* nennt die ACL- und Ordneränderungen.
- **Vergleich:** Geänderte Freigabe-Rechte zeigten sich nur an den Folgen („Lesen“ → „Ändern“ bei jeder Person), nicht als Ursache. Sie stehen jetzt auf der Seite *Vergleich* bei den ACL- und Ordneränderungen, in Excel und PDF als eigener Bereich *Freigabe* und mit ihrer Zahl auf der Befehlszeile. Neue und entfallene Freigaben nennt der Vergleich, wenn der andere Lauf alle Freigaben des Servers aufgelistet hat (Ziel `\\server` oder „.“).
- **Vergleich:** Gelöschte Konten, die noch in einer Zugriffsliste stehen, erschienen als bloße SID, obwohl der ältere Lauf ihren Namen kennt. Seite *Vergleich* und Berichte mit Vergleich schreiben jetzt „Name (gelöscht)“.
- **Vergleich:** Ließ sich der ältere Lauf nicht lesen, blieb die App nach einem Scan stumm, und ein gespeicherter Lauf ließ sich gar nicht erst öffnen, wenn sein Vorgänger beschädigt war. Der Lauf wird jetzt immer geladen, und eine Warnung nennt den Grund mit ZUT-0402; denselben Code zeigt die Befehlszeile nach einem Scan mit `--vergleich`.
- **Übersicht:** Nach einem Scan stand die grüne Erfolgsmeldung „1 Ordner geprüft“ auch dann da, wenn kein Ziel erreichbar war. Nicht geprüfte Ziele machen sie jetzt zu einer Warnung mit ihrer Zahl, und ein nicht erreichbares Ziel zählt nicht mehr als geprüfter Ordner (auch auf der Befehlszeile und in den Berichten).
- **Befehlszeile:** Eine ungültige Zahl zu `--depth` oder `--deep-from` meldete Zutritt mit dem deutschen Namen der Option (`--tiefe`, `--ausnahme-ab`). Die Meldung nennt sie jetzt so, wie sie getippt wurde.
- **Befehlszeile:** Lag die mit `--db` angegebene Datenbank in einem gesperrten Ordner, etwa im Profil eines Dienstkontos, meldete `liste` „Noch keine Datenbank vorhanden“ mit Exitcode 0 und `bericht`, es gebe sie nicht. Beide nennen jetzt den verweigerten Zugriff (ZUT-0201, Exitcode 3).
- **Diagnosepaket** „Ohne Namen und Adressen“: Stand in einem Pfad ein Apostroph (`'D:\Personal\Müller's Akten\…'`), blieben Teile von Namen dahinter lesbar. Der ganze Pfad entfällt jetzt; stehen zwei Pfade in einer Zeile, auch der Text dazwischen.
- **Wer darf hier rein** verschwieg Gruppen, deren Mitglieder nicht gelesen werden konnten: Durfte nur eine solche Gruppe hinein, stand dort „Keine einzelne Person hat hier Zugriff“. Ein Hinweis nennt jetzt jede berechtigte Gruppe ohne lesbare Mitglieder und jedes nicht zuzuordnende Konto mit seinem Recht, auch bei Läufen ohne Gruppenauflösung. Die Seite *Personen* und die Befehlszeile sagen, bei wie vielen Gruppen die Mitglieder fehlen.
- **Wer darf hier rein** führte *Domänen-Benutzer* und *VORDEFINIERT\Benutzer* als Personen auf; der Hinweis, dass praktisch jede angemeldete Person hineindarf, fehlte. Beide zählen jetzt wie *Jeder* als breite Gruppe.
- Seiten *Ordner* und *Personen*: Stand statt der Liste nur ein Satz („Keine einzelne Person hat hier Zugriff“), lag er auf den Spaltenköpfen der Tabelle.
- Seite *Ordner*: Die farbigen Punkte im Baum (Befund Hoch, Mittel, Niedrig) fehlten, wenn die Oberfläche nicht auf Deutsch lief.
- **Strg+C** in den Tabellen ließ Spalten wie *Pfad*, *Schwere* und *Person* leer; in den Listen *Befunde*, *Personen* und *Wer darf hier rein* kopierte es nichts. Jetzt steht die ganze Zeile in der Zwischenablage, mit dem vollen Kontonamen.

### Geändert
- Seiten *Vergleich* und *Personen*: Doppelklick oder Eingabetaste auf einer Zeile zeigt den Ordner auf der Seite *Ordner*, wie bisher schon bei den Befunden.
- Ein Lauf wartet beim Speichern bis zu zwei Minuten (bisher 30 s), wenn ein anderes Zutritt die Datenbank gerade beschreibt, etwa weil dort ein Lauf gelöscht wird.
- **Doku:** Für den Start als Administrator und für geplante Aufgaben mit höchsten Rechten empfiehlt `docs/installation.md` jetzt die MSI statt der einzelnen `Zutritt.exe`. Die Einzeldatei entpackt Bibliotheken nach `%TEMP%`, und .NET prüft sie beim nächsten Start nicht: Wer dort schreiben darf, könnte sie austauschen.
- **Herkunftsnachweis:** `docs/installation.md` und der Text der Releases nennen den Befehl (`gh attestation verify`), mit dem sich prüfen lässt, dass eine Datei von der CI dieses Repos stammt. Den Nachweis selbst gibt es seit 1.0.0.
- Doku berichtigt: Windows Server 2019 oder neuer steht bei den Voraussetzungen; der Befehl zur stillen Installation im README nannte noch die Datei von 0.1.1; laut README war Active Directory nur gegen ein nachgebautes Verzeichnis geprüft, richtig ist: von Hand gegen eine Testdomäne. `docs/limitations.md` nennt, dass der Vergleich auf einem gelöschten Ordner „mehr Rechte“ melden kann, `docs/command-line.md`, dass relative Pfade als Ziel für Vergleich und Formular nicht taugen.
- `docs/data-and-privacy.md`: Bei einem Pfad durch einen DFS-Namensraum spricht Zutritt auch die Server an, auf die die DFS-Verknüpfungen zeigen, und bei Gruppen mit Mitgliedern aus vertrauten Domänen deren Domänencontroller (beides seit 1.0.0, dort nicht genannt).
- `SECURITY.md` und Issue-Auswahl: Ohne GitHub-Konto geht die Meldung einer Sicherheitslücke per E-Mail an security@ict-baden.de (Policy: https://ict-baden.de/sicherheit/) statt über die Kontaktseite. Kunden mit Supportvertrag bekommen Sicherheitsupdates zusätzlich für die vorherige Hauptversion, bis zwölf Monate nach Erscheinen der Nachfolgerin (auch in `docs/installation.md` und `docs/limitations.md`).
- README, `SUPPORT.md` und `docs/` schreiben im Fließtext „ICT Baden“ ohne Bindestrich; technische Kennungen und die Texte der Info-Seite bleiben unverändert. `docs/development.md` nannte als `Manufacturer` der MSI noch „ICT-Baden“; richtig ist „ICT Baden GmbH“ (seit 1.0.0).
- `CLAUDE.md` nennt keine internen Repos mehr und verweist auf `CONTRIBUTING.md` und `docs/development.md`.
- Tests: Vornamen aus der Testliste entfernt (`DemoDataTests`).
- Pakete aktualisiert: Microsoft.Data.Sqlite, System.DirectoryServices.AccountManagement und System.Security.Cryptography.Pkcs 10.0.16 (bisher 10.0.13), damit SQLitePCLRaw 2.1.14 mit SQLite 3.54.0 (bisher 3.53.3); für Tests und Stückliste Microsoft.NET.Test.Sdk 18.13.0, xunit.runner.visualstudio 4.0.2 und CycloneDX 6.3.2. Ein Test vergleicht jetzt auch die SQLite-Version in `THIRD-PARTY-NOTICES.txt` mit der ausgelieferten Engine.
- Die Stückliste (`Zutritt-…-sbom.cdx.json`) nennt jetzt auch die SQLite-Engine, die in `e_sqlite3.dll` steckt; bisher fand ein Schwachstellen-Scan der Stückliste nichts zu ihr.
- Der Nachtlauf baut `latest` auch dann neu, wenn es eine neuere .NET-Laufzeit gibt und sich an Zutritt nichts geändert hat. Bisher blieb `latest` nach einem Sicherheitsupdate von .NET auf der alten Laufzeit stehen.
- CI: Alle Actions sind auf einen Commit festgelegt statt auf ein Tag, `actions/checkout` hinterlässt kein Token im Arbeitsordner, jeder Job hat eine Zeitgrenze; ein Prüfschritt achtet darauf. Pakete mit bekannten Schwachstellen erscheinen als Warnung am Lauf. Dependabot schlägt alle Updates der Actions in einem PR vor und lässt 11.x der .NET-Pakete aus, solange Zutritt auf .NET 10 steht.

### Sicherheit
- Eine `netapi32.dll` oder `dwmapi.dll` im selben Ordner wie `Zutritt.exe` hatte Vorrang vor der von Windows. Wer in diesen Ordner schreiben konnte (Download-Ordner, Freigabe), konnte so Code mit den Rechten dessen ausführen, der Zutritt dort startet. Zutritts eigene Aufrufe laden Windows-Bibliotheken jetzt nur noch aus dem Systemordner; betroffen waren die einzelne `Zutritt.exe` und das ZIP. Die Grafikbibliotheken des Fensters (WPF) suchen einzelne DLLs weiterhin zuerst neben dem Programm: `Zutritt.exe` deshalb nicht aus einem Ordner starten, in den andere schreiben dürfen (`docs/installation.md`).

### English

This version adds what scheduled scans under a service account were missing, and it corrects the comparison and several ratings. **The first run after the update can show other findings, and `scan` can return a higher exit code, although nothing has changed on your servers** – see *Ratings that can change* below. The database keeps its format, and existing commands, options and scheduled tasks keep working.

Not code-signed yet – check the files against `SHA256SUMS.txt`. The changes for accounts and groups of trusted domains are tested against a simulated directory only, not against a real trust. What Zutritt cannot see or decide: [Limitations](https://github.com/ict-baden/zutritt/blob/v1.1.0/docs/limitations.md).

#### New
- **Delete runs on the command line:** `delete <id> …` (German `loeschen`) removes saved runs for good, without asking, also in the database of another account (`--db`). If one of the ids does not exist, nothing is deleted.
- **Keep only the newest runs:** `scan … --keep N` (`--behalten`) deletes older runs with the same targets after the scan. It counts runs, not days, and is off unless you ask for it. After a run with exit code 3 nothing is deleted.
- **Open another database in the window:** `Zutritt.exe --db <path>`, or *Open another database …* on the *Info* page. This shows the runs of a scheduled task with folders, people and comparison; so far there were only `list` and `report`.
- **Use the settings of an earlier run:** two buttons on the overview fill in targets and options for a new scan. When Zutritt starts, the form now holds those of your newest run instead of being empty; the scan still starts only when you click.

#### Fixed – ratings that can change
- **Folders whose permissions could be read but not their contents** counted as not checked at all: “Everyone: Modify” there gave no finding. They are now evaluated, and ZT09 says that something may be missing below.
- **The right to delete without the right to write** was shown as less than it is. It now counts as *Modify*; for a broad group that is ZT01 (high) instead of ZT02 (medium).
- **Write without read** (a drop folder) was shown as *Read* through a share that only allows reading. Such a share does not let writing through, so it is now *No access* – or *List contents* if attributes or permissions can be read.
- **Several shares over the same local folder:** only one of them counted, so people could appear without access although they had it through another share. Now the highest level over all shares counts. UNC paths were not affected.
- **Junctions, symbolic links and mounted volumes** were left out without a word. They are still not followed, but the run now names them as not checked (ZT09, info).
- **Accounts of trusted domains** were reported as orphaned (ZT04), with the advice to remove the entry, when their domain merely did not answer. On a PC in a domain they now stay *Unknown* unless another account of the same domain could be resolved.
- **DFS:** local groups were also read from the domain controller behind the domain name, so its administrators appeared on folders of the file server.
- *Who can get in* now names groups whose members could not be read, and treats *Domain Users* and *BUILTIN\Users* as broad groups instead of listing them as people.
- **Active Directory:** one member from a trusted domain that was deleted or unreachable made the whole group unreadable. In that case Zutritt now reads the members directly from its own domain.
- The number of folders with their own permissions is the same everywhere; the command line and the reports used to include unreadable folders. Folders that merely inherit and are stored only because of a read error do not count either, nor does the comparison list them as new or gone.

#### Fixed – comparison
- What the newer run could not check – server off, folder or share unreadable – no longer counts as resolved or gone, but as *Not checked*. The other way round, a run that could not check anything is no longer used as the previous run if there is a better one.
- It names causes it used to leave out: new and removed entries of a folder, changed share permissions, new and removed shares. Deleted accounts keep the name the older run knew.
- Groups whose members could be read completely in only one of the runs no longer make their members look as if they had gained or lost access. A note also says when the members of a group could not be read completely in either run; there, only the members that were read are compared.
- If the older run cannot be read, the new one is still loaded, with a warning (ZUT-0402).

#### Fixed – everything else
- **Deleted runs** could still be found in the database files. Deleting now overwrites them and writes the file anew; the next deletion also removes what earlier versions left behind.
- `list` and `report` on a database in a locked folder said that there was no database. They now name the denied access; `list` ends with exit code 3 (ZUT-0201) instead of 0. If there is no file, it is still 0.
- After a scan, the green message also appeared when a target had not been reachable. It is now a warning with the number of targets not checked.
- The diagnostics package *Without names and addresses* could leave parts of a path behind an apostrophe readable.
- <kbd>Ctrl</kbd>+<kbd>C</kbd> copies the whole row in every table; the coloured dots in the folder tree appear in every language.

#### Changed
- Comparison and *People*: a double-click or <kbd>Enter</kbd> on a row shows the folder.
- Updated libraries: SQLite 3.54.0 and the .NET packages 10.0.16. The bill of materials now lists the SQLite engine.
- Documentation: Windows Server 2019 or later in the requirements, how to check the build provenance of a file, and why to use the MSI rather than the single `Zutritt.exe` when Zutritt runs with administrator rights.

#### Security
- A `netapi32.dll` or `dwmapi.dll` next to `Zutritt.exe` was loaded instead of the one from Windows. Zutritt's own calls now load Windows libraries only from the system folder; the single exe and the ZIP were affected. The graphics libraries of the window (WPF) still look next to the program first, so do not start `Zutritt.exe` from a folder others can write to.

## [1.0.0] – 2026-11-23

Erste öffentliche Version. Sie enthält, was als 0.1.3 vorgesehen war (nie veröffentlicht), und die Korrekturen aus dem Test gegen eine echte Domäne (Windows Server 2025, Domänencontroller mit DFS, Mitgliedsserver). Ab jetzt braucht eine Änderung, die Befehlszeile, Exit-Codes oder die Datenbank bricht, eine neue Hauptversion.

### Behoben
- **DFS-Pfade** (`\\domäne\namensraum\…`) bekamen die Freigabe-Rechte der Freigabe des Namensraums statt der Freigabe, auf der die Ordner wirklich liegen. Der Bericht zeigte dadurch weniger Zugriff, als bestand – im Test „Lesen“, obwohl der Benutzer über denselben Pfad schreiben konnte. Zutritt löst DFS-Wurzel und DFS-Verknüpfungen jetzt auf die Zielfreigabe auf (als Ziel, auf dem Weg zum Ziel und beim Durchlaufen des Namensraums); ist die Zielfreigabe nicht lesbar, zählt NTFS allein (ZT13).
- Einträge für **„Diese Organisation“** (`S-1-5-15`) zählten für niemanden: Ein Ordner, auf den jedes Konto schreiben durfte, erschien als „nur Administratoren“, ohne Befund. Die Identität gehört jetzt zum Token jedes Kontos und gilt als breite Gruppe (ZT01, ZT02).
- Seite *Personen*: Eine Mitgliedschaft, die Windows nur stillschweigend vergibt (Jeder, Authentifizierte Benutzer, Diese Organisation), erschien als bloße SID, wenn kein Eintrag im Lauf sie nannte. Sie trägt jetzt ihren Namen.
- Release einer Vorabversion (Tag wie `v1.0.0-rc1`): Der Schalter `--prerelease` kam beim Aufruf von `gh release create` in einzelnen Zeichen an, das Release wäre nicht entstanden. Getaggte Versionen ohne Bindestrich waren nicht betroffen.

### Geändert
- **Herausgeber:** Lizenz, Dateieigenschaften, MSI (*Hersteller*) und die Info-Seite nennen die Firmierung aus dem Impressum, „ICT Baden GmbH“ (bisher „ICT-Baden“). Der Registry-Schlüssel der MSI und der `UpgradeCode` bleiben gleich, ein Update über ältere Versionen funktioniert wie bisher.
- **Doku:** Zutritt ist gegen eine echte Domäne geprüft (Windows Server 2025, ein Domänencontroller, ein Mitgliedsserver, DFS); `docs/limitations.md` nennt, was dabei ungeprüft blieb (mehrere Domänen, Vertrauensstellungen, NAS). Neu beschrieben: DFS, die Identitäten im Zugriffstoken und Einträge für Anmeldearten, die für niemanden zählen. Die Einstufung „early version“ und „Pre-release“ entfällt, „nicht signiert“ bleibt. `docs/limitations.md` nannte für einen Lauf ohne ein einziges geprüftes Ziel Exitcode 0; richtig ist 3.
- README mit Abschnitt *Publisher*; `SUPPORT.md` verweist auf Kontaktseite sowie Support und Preise; Sicherheitslücken lassen sich auch ohne GitHub-Konto melden (Issue-Auswahl).
- Öffentliche Dateien nennen keine internen Repos mehr.

### English

First public version. Zutritt was checked by hand against a real domain (Windows Server 2025, a domain controller with DFS and a member server) and compared with the Windows access check and with real access over SMB; this release fixes the two cases in which it showed less access than there was. From now on, a change that breaks the command line, the exit codes or the database needs a new major version.

Not code-signed yet – check the files against `SHA256SUMS.txt`. What Zutritt cannot see or decide: [Limitations](https://github.com/ict-baden/zutritt/blob/main/docs/limitations.md).

#### Fixed
- **DFS paths** (`\\domain\namespace\…`) were rated with the share permissions of the namespace share instead of the share the folders really live on. The report then showed less access than there was – in the test *Lesen* (read) although the user could write through the same path. Zutritt now resolves the DFS root and DFS links to the target share (for the target, on the way to it and while walking the namespace); if the target share cannot be read, NTFS alone counts (ZT13).
- Entries for **“This Organization”** (`S-1-5-15`) counted for no one: a folder every account could write to appeared as “administrators only”, without a finding. The identity is now part of every account's token and counts as a broad group (ZT01, ZT02).
- *Personen* page: a membership that Windows grants implicitly (Everyone, Authenticated Users, This Organization) appeared as a bare SID when no entry in the run named it. It now shows its name.
- Releasing a pre-release version (a tag like `v1.0.0-rc1`): the switch `--prerelease` reached `gh release create` as single characters, so the release would not have been created. Tagged versions without a hyphen were not affected.

#### Changed
- **Publisher:** licence, file properties, the MSI (*Manufacturer*) and the *Info* page name the company as in the legal notice, ICT Baden GmbH (so far “ICT-Baden”). The registry key of the MSI and its `UpgradeCode` are unchanged; updating over older versions works as before.
- **Documentation:** tested against a real domain; `docs/limitations.md` says what was not tested (several domains, trusts, NAS). New: DFS, the identities in the access token, and entries for sign-in types that count for no one. `docs/limitations.md` gave exit code 0 for a run in which no target could be checked; it is 3.
- The README has a *Publisher* section; `SUPPORT.md` points to the contact page and to support and pricing; vulnerabilities can also be reported without a GitHub account.

## [0.1.2] – 2026-10-22

### Behoben
- MSI: Nach einem Update vom rollierenden Build `latest` (oder einem anderen Build von main) auf ein Tag-Release fehlte `Zutritt.exe`. Das Tag-Release trug die Dateiversion `x.y.z.0`, älter als die der Builds von main derselben Version (`x.y.z.<Lauf>`); Windows Installer kopierte die Exe deshalb nicht, entfernte aber die alte. Jetzt trägt die Dateiversion immer die Lauf-Nummer, auch beim Tag, und die MSI ersetzt jede Datei, deren Version abweicht (`REINSTALLMODE=dmus`). Betroffen waren v0.1.0 und v0.1.1, wenn sie über einen Build von `latest` derselben Version installiert wurden; die MSI 0.1.2 bringt `Zutritt.exe` zurück.

### Geändert
- Die CI installiert jede MSI über den Build von `latest`, über das letzte Tag-Release und über ein Paket derselben Version mit neuerer Exe und prüft danach alle Dateien, die Dateiversion und den Start von `Zutritt.exe`.
- Die CI prüft die Syntax aller PowerShell-Schritte der Workflows und aller Skripte, auch der Schritte, die nur bei Tags laufen; ein typografisches Anführungszeichen als String-Begrenzer gilt als Fehler. Den Release-Text erzeugt sie schon im Pull Request, sobald der CHANGELOG den Abschnitt der Version hat.

### English

Fixes an MSI update that could leave out `Zutritt.exe`.

#### Fixed
- MSI: after updating from the rolling `latest` build (or another build of `main`) to a tagged release, `Zutritt.exe` was missing. The tagged release had the file version `x.y.z.0`, older than that of `main` builds of the same version (`x.y.z.<run>`), so Windows Installer did not copy the exe but still removed the old one. The file version now always ends in the run number, for tagged releases too, and the MSI replaces every file whose version differs (`REINSTALLMODE=dmus`). This affected v0.1.0 and v0.1.1 when installed over a `latest` build of the same version; installing 0.1.2 restores `Zutritt.exe`.

#### Changed
- Every MSI is now tested in CI by installing it over the `latest` build, over the last tagged release and over a package of the same version with a newer exe; afterwards all files, the file version and the start of `Zutritt.exe` are checked.
- CI checks the syntax of every PowerShell step and script, including the steps that only run for tagged releases, and generates the release notes in the pull request already (when the changelog has the version's section).

## [0.1.1] – 2026-10-21

### Geändert
- Kopf der Navigation und erste Zeile von `--info` führen den Untertitel wie Fenstertitel und Seite *Info*: „Zutritt – Freigaben-Rechte“ (englisch „Share Permissions“).
- *Datenschutz* auf der Seite *Info* und in `--info` führt auf die Datenschutzerklärung von Zutritt auf der Webseite, `https://ict-baden.de/datenschutz/zutritt/`. Die Einzelheiten stehen weiter in `docs/data-and-privacy.md`.
- Releases einer Version tragen den englischen Abschnitt dieses CHANGELOG mit der Liste der Dateien als Text, statt automatisch erzeugter Notizen. Der Text des rollierenden Builds `latest` ist englisch.

### Behoben
- Die Bilder der Doku zeigen deutsche Daten- und Zahlenformate statt amerikanischer, und die Seite *Info* in den Bildern sagt nicht mehr, die Sprache sei durch `ZUTRITT_LANGUAGE` vorgegeben. Dafür formatieren `--screenshots` und `--demo-bericht` Daten und Zahlen in der Sprache der Bilder.
- Die Zahl der Befunde je Schweregrad auf der Seite *Befunde* folgt dem Gebietsschema von Windows (war fest deutsch, z. B. „1.234“ auch bei englischer Oberfläche).

### English

Maintenance release: the product name with its subtitle everywhere, the privacy link on the ICT-Baden website, release notes, number formats and documentation images.

#### Changed
- The header of the navigation and the first line of `--info` carry the subtitle, as the window title and the *Info* page already did: “Zutritt – Share Permissions” (German “Freigaben-Rechte”).
- *Privacy* on the *Info* page and in `--info` opens Zutritt's privacy notice on the ICT-Baden website, `https://ict-baden.de/datenschutz/zutritt/`. The details remain in `docs/data-and-privacy.md`.
- Releases of a version use the English part of the changelog with the list of files as their notes instead of generated notes. The notes of the rolling `latest` build are in English.

#### Fixed
- The documentation images show German date and number formats instead of US ones, and the *Info* page in the images no longer says that the language is set by `ZUTRITT_LANGUAGE`. For this, `--screenshots` and `--demo-bericht` format dates and numbers in the language of the images.
- The number of findings per severity on the *Findings* page follows the Windows regional format (it was always German, e.g. “1.234” in the English interface too).

## [0.1.0] – 2026-10-21

### Neu
- Erste Version.
- Scan von Freigaben (`\\server\freigabe`), ganzen Servern (`\\server`), lokalen Ordnern und allen Freigaben dieses Rechners (`.`): Freigabe-Berechtigungen und NTFS-Rechte, nur lesend. Abzweigungen (Junctions) werden vermerkt, nicht verfolgt.
- Gruppen bis zu einzelnen Personen aufgelöst, verschachtelt und mit Schutz vor Zyklen: lokale Konten und Gruppen des gescannten Servers, auf Rechnern in einer Domäne auch Active Directory der eigenen Domäne.
- Effektive Rechte wie Windows sie berechnet: Einträge in gespeicherter Reihenfolge (auch nicht kanonische Listen), Verweigern-Einträge, Vererbung, *OWNER RIGHTS*, Freigabe und NTFS zusammen – in der CI Bit für Bit gegen die Zugriffsprüfung von Windows (AuthZ) abgeglichen.
- ZT15 meldet Zugriffslisten, die nicht in kanonischer Reihenfolge stehen (Verweigern hinter Erlauben, explizit hinter geerbt) – dort gewährt Windows anderes, als die Einträge auf den ersten Blick versprechen.
- 15 Prüfregeln ZT01–ZT15 mit Erklärung und Empfehlung, z. B. breite Gruppe darf schreiben, verwaiste SID, Recht direkt an eine Person, Rechte weichen von der Vererbung ab (verschobene Ordner).
- Seiten *Übersicht*, *Befunde*, *Ordner* („Wer darf hier rein“), *Personen*, *Vergleich*, *Bericht* und *Info*, hell und dunkel.
- Vergleich mit dem vorigen Lauf: neue und behobene Befunde, geänderte Einträge und Gruppenmitgliedschaften, wer jetzt mehr oder weniger darf.
- Bericht als Excel-Datei mit Filtern und als PDF mit Deckblatt, Zusammenfassung, Befunden und Block zum Abzeichnen.
- Verlauf pro Benutzer in einer SQLite-Datei unter `%LocalAppData%\Zutritt`.
- Befehlszeile `scan`, `liste` und `bericht` mit den Exitcodes 0–3 für geplante Aufgaben und Monitoring.
- Demo-Modus `--demo` mit eingebauten Beispieldaten.
- MSI für die Verteilung per Intune oder GPO, Einzeldatei `Zutritt.exe` ohne Installation und ZIP für die installierte .NET 10 Desktop Runtime.
- Release `latest` mit festen Dateinamen (`Zutritt-x64.msi`, `Zutritt.exe`, `Zutritt-win-x64-framework.zip`), in jedem Release `SHA256SUMS.txt` und eine Stückliste der ausgelieferten Bestandteile samt .NET- und Windows-Desktop-Runtime-Paketen mit ihren Versionen (SBOM, CycloneDX). Die Dateien werden signiert, sobald Artifact Signing eingerichtet ist.
- MIT-Lizenz, Lizenzen der Fremdbestandteile in `THIRD-PARTY-NOTICES.txt`, Wege für Hilfe und Sicherheitsmeldungen in `SUPPORT.md` und `SECURITY.md`.
- Seite *Info* nach den Richtlinien: Version mit Build (Commit), © und MIT-Lizenz mit Lizenztext, Drittanbieter-Lizenzen, Links zu Hilfe & Support, Quellcode, Datenschutz, Impressum und Webseite, der Satz „Diese Software sendet keine Daten an ICT-Baden.“ Links öffnen nur http/https.
- Befehlszeile `--version` (`-v`), `--info` und `--lizenzen`.
- Protokoll für den Support unter `%LocalAppData%\Zutritt\logs`: eine Datei je Tag, 7 Tage, höchstens 1 MB je Tag, ohne Rechte, Mitglieder und Kontennamen (die häufigsten Fehlerarten eines Scans ohne Gruppen-, Domänen- und Pfadnamen); unerwartete Fehler werden mitgeschrieben.
- *Info* › *Diagnosepaket erstellen*: Version, Systemangaben und Protokoll als ZIP, standardmäßig ohne Namen, Pfade und Adressen.
- Zeitlimits: Ein Verzeichnis oder eine Kontenauflösung, die 60 Sekunden nicht antwortet, wird im Lauf nicht mehr gefragt; Freigabelisten und Freigaben bekommen 2 Minuten. Der Lauf hängt nicht mehr an einem Server, der nie antwortet.
- Demo-Daten mit Rollenkonten (z. B. `MUSTER\qc.leitung`, „Labor Mitarbeitende 01“) statt Personennamen.
- Neues App-Icon (Tür im Verlauf #22C3A6 → #3B6CF6), Banner und Screenshots der Doku neu erzeugt.
- Auswertung, Vergleich, Speicher und Berichte (`Zutritt.Core`) sind plattformneutral und werden in der CI auch unter Linux getestet; alles Windows-Eigene liegt in `Zutritt.Platform.Windows`. Zutritt selbst bleibt an Windows gebunden (NTFS, Freigaben, SAM, Active Directory).
- `--screenshots` bricht ab, statt in einer getrennten Windows-Sitzung leere Bilder zu schreiben.
- Oberfläche, Befehlszeile und Berichte in fünf Sprachen: Englisch, Deutsch, Spanisch, Französisch und Chinesisch (vereinfacht). Spanisch, Französisch und Chinesisch sind maschinell vorübersetzt und noch nicht von Muttersprachlern gegengelesen. Die Sprache folgt Windows (sonst Englisch), lässt sich auf der Seite *Info* umstellen (`%LocalAppData%\Zutritt\settings.json`, gilt ab dem nächsten Start), für alle Benutzer vorgeben (`%ProgramData%\Zutritt\settings.json`) und mit der Umgebungsvariable `ZUTRITT_LANGUAGE` erzwingen. Zahlen und Daten folgen dem Gebietsschema von Windows. Auch die eingebaute Demo spricht die eingestellte Sprache. Protokoll und Diagnosepaket bleiben deutsch und ersetzen Namen in den Meldungen jeder Sprache.
- Fehlermeldungen tragen einen Code `ZUT-xxxx` in jeder Sprache (Liste in `docs/error-codes.md`).
- Befehle und Optionen der Befehlszeile gibt es auch englisch, gleichwertig zu den deutschen: `list`, `report`, `--help`, `--licenses`, `--files`, `--depth`, `--deep-from`, `--no-groups`, `--include-admin-shares`, `--report`, `--compare`.

### Geändert
- Die CI prüft die MSI wieder mit den ICE-Regeln, installiert sie bei jedem Build auf dem Runner, startet `--info` und einen kleinen Scan, deinstalliert sie und sucht nach Resten.
- ZT08 heißt „Freigabe: alle dürfen ändern“ statt „Jeder Vollzugriff“ – die Regel meldet *Jeder* oder *Authentifizierte Benutzer* schon ab „Ändern“ auf der Freigabe.
- `scan` endet mit Exitcode 3, wenn nichts geprüft werden konnte (Server aus, einzige Freigabe nicht lesbar), damit eine geplante Aufgabe nicht sauber aussieht. Die Zusammenfassung *Achtung: N von M Zielen bzw. Freigaben konnten nicht geprüft werden* zählt jetzt auch Server, deren Freigabeliste nicht lesbar ist; ein Ordner mit unlesbaren Rechten zählt als geprüft, wenn darunter etwas lesbar war.
- Die Dateiversion von `Zutritt.exe` trägt die Build-Nummer als vierte Stelle (wie die MSI), statt bei jedem Build 0.1.0.0.

### Behoben
- Ein fertiger Scan geht nicht mehr verloren, wenn das Speichern in der Datenbank scheitert. Die Befehlszeile prüft Datenbank und Berichtsordner jetzt vor dem Scan und bricht ab, bevor gescannt wird; scheitert das Speichern trotzdem, schreibt sie die Berichte und endet mit Exitcode 3. Die Oberfläche lädt den Lauf in diesem Fall trotzdem und weist darauf hin, dass er nicht gespeichert ist.
- Der Vergleich zweier Läufe mit anderem Umfang (z. B. einmal mit Dateien, einmal nur bis Tiefe 1, mit und ohne administrative Freigaben oder mit anderer Ebene für versteckte Ausnahmen) meldet keine scheinbar entfallenen Rechte und „behobenen“ Befunde mehr: Verglichen wird nur, was beide Läufe erfasst haben, und Vergleichsseite, Befehlszeile, PDF und Excel weisen auf den abweichenden Umfang hin. Der automatische Vergleich nimmt bevorzugt den letzten Lauf mit denselben Einstellungen.
- `scan D:` und `scan D:\` gelten beim Vergleich als dasselbe Ziel; Läufe, die frühere Ausgaben mit `scan D:` gespeichert haben, findet der automatische Vergleich weiterhin. Die Warnung „andere Ziele“ auf der Vergleichsseite ordnet Ziele genauso zu wie der automatische Vergleich (abschließendes `\`, `/`).
- Die Kachel der Vergleichsseite heißt „ACL- und Ordneränderungen“, weil sie auch Ordner mit neuen oder entfallenen eigenen Rechten zählt (Befehlszeile und Berichte zählen die ACL-Änderungen allein).
- Impressum-Link in App, `--info`, README und SUPPORT.md zeigt auf `https://ict-baden.de/impressum/`, der Link *Webseite* auf die Produktseite `https://ict-baden.de/produkte/zutritt/`. Kontakt für Supportvertrag und Sicherheitsmeldungen ohne GitHub-Konto: die Kontaktseite `https://ict-baden.de/#kontakt`.
- Spanische, französische und chinesische Namen der Windows-Konten (*Tout le monde*, *Usuarios autentificados* …) wie in lokalisiertem Windows statt Englisch; die Sprachauswahl kennzeichnet maschinell übersetzte Sprachen.
- Fenstertitel und Seite *Info* führen den Untertitel „Zutritt – Freigaben-Rechte“ (englisch „Share Permissions“), damit der Name nicht mit Zutrittskontrolle verwechselt wird.
- Ein MSI-Update oder eine Deinstallation beendet eine laufende Zutritt-Befehlszeile mit Exitcode 3 (Fehler oder Abbruch) statt 1 – für eine geplante Aufgabe hieß 1 „Befunde Mittel“.
- Die Fortschrittszeile der Befehlszeile brach den Scan in Konsolen mit etwa 57 bis 75 Spalten Breite ab.
- Chinesische Schriftzeichen in Ordner- und Kontonamen erscheinen im PDF nicht mehr als leere Kästchen, sofern Windows eine Schrift mit ihnen hat (z. B. DengXian, SimHei); bei chinesischer Oberfläche ist der ganze Bericht in dieser Schrift gesetzt.
- Die Seite *Info* fragt die Datenbank nicht mehr im UI-Thread ab, sondern über die Warteschlange des Speichers.
- Ließ sich die Datenbank beim Start nicht öffnen, meldete die Übersicht nach einem Scan „Scan abgeschlossen“ ohne Hinweis, dass der Lauf nicht gespeichert ist; jetzt kommt dieselbe Warnung wie bei gescheitertem Speichern.
- Ein Vergleich zwischen einem Lauf mit und einem ohne aufgelöste Gruppen (`--ohne-gruppen`) listete ZT11 (leere Gruppe) unter „Behobene Befunde“.
- Antwortet ein Domänencontroller nicht, gibt das Zeitlimit die Abfrage auf – am Ende des Scans wartete das Schließen der AD-Verbindung aber trotzdem auf sie, und Oberfläche oder geplante Aufgabe wurden nicht fertig.
- Das anonymisierte Diagnosepaket ersetzt jetzt auch die DNS-Domäne des Rechners, Namen in LDAP-Pfaden (*CN=…*, *OU=…*, *DC=…*), Pfade mit Leerzeichen in der Mitte und Pfade in .NET-Meldungen (`…`).

### Entfernt
- Die Pakete enthalten die Windows-SDK-Projektion (`Microsoft.Windows.SDK.NET.dll`, `WinRT.Runtime.dll`, rund 25 MB, Lizenz des Windows SDK) und die PDFsharp-Zusatzbibliotheken `PdfSharp.WPFonts.dll` (Segoe-WP-Schriften), `PdfSharp.Snippets.dll` und `PdfSharp.Quality.dll` nicht mehr. Zutritt hat keine davon benutzt; Ziel ist jetzt `net10.0-windows` ohne Windows-SDK-Version, Mindestversion bleibt Windows 10 1809 / Server 2019.

### Sicherheit
- System.Security.Cryptography.Pkcs auf 10.0.13 festgelegt: PDFsharp brachte 8.0.1 mit bekannten Schwachstellen (GHSA-846f-f764-76mx, GHSA-2fmv-rv2c-59x7) mit.

### English

First version of Zutritt – Share Permissions: shows who can access what on Windows file shares, and through which group.

- **Scan** shares (`\\server\share`), whole servers (`\\server`), local folders and all shares of this PC (`.`): share and NTFS permissions, read-only.
- **Groups resolved to people**, nested and protected against cycles: local accounts and groups of the scanned server and, on domain-joined PCs, Active Directory of the PC's own domain.
- **Effective access computed like Windows**: entries in stored order (including non-canonical lists), deny entries, inheritance, *OWNER RIGHTS*, share and NTFS together – compared bit for bit with the Windows access check (AuthZ) in CI.
- **15 rules ZT01–ZT15** with explanation and recommendation, e.g. broad group can write, orphaned SID, rights granted to a person directly, inheritance differs from the parent (moved folders), entries not in canonical order.
- **Pages** *Overview*, *Findings*, *Folders* (who can get in here), *People*, *Comparison*, *Report* and *Info*, light and dark.
- **Comparison** with the previous run: new and resolved findings, changed entries and group memberships, who can now do more or less; runs with a different scope are compared only where both looked.
- **Reports** as an Excel workbook with filters and as a PDF with cover, summary, findings and a sign-off block.
- **History** per user in a SQLite file under `%LocalAppData%\Zutritt`.
- **Command line** `scan`, `list` and `report` (German spellings too) with exit codes 0–3 for scheduled tasks and monitoring; `--version`, `--info` and `--licenses`.
- **Five languages** for the window, the command line and the reports: English, German, and machine-translated Spanish, French and Chinese (simplified), following Windows and switchable on the *Info* page. Error messages carry a code `ZUT-xxxx`.
- **Support without telemetry**: a 7-day log without permissions or account names, and a diagnostics package that replaces names and addresses by default. The software sends no data to ICT-Baden.
- **Packages**: MSI for Intune or Group Policy, single-file `Zutritt.exe` and a ZIP for PCs with the .NET 10 Desktop Runtime, each release with `SHA256SUMS.txt` and a bill of materials (CycloneDX).

<!-- Abschnitte nach Bedarf: Neu, Geändert, Behoben, Entfernt, Sicherheit -->
