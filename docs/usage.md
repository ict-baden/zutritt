<sub><a href="../README.md">Zutritt</a> › <a href="../README.md#documentation">Documentation</a> › Using the app</sub>

# Using the app

A walk through every page of the Zutritt window. The interface comes in five languages ([Languages](#languages)); the screenshots and the labels quoted here show the German interface, each with a translation.

**Contents:** [Start and navigate](#start-and-navigate) · [Übersicht – scan and runs](#übersicht--scan-and-runs) · [Befunde – findings](#befunde--findings) · [Ordner – folders](#ordner--folders) · [Personen – people](#personen--people) · [Vergleich – comparison](#vergleich--comparison) · [Bericht – report](#bericht--report) · [Info](#info) · [Glossary](#glossary)

> [!NOTE]
> All screenshots show the built-in demo data (domain *MUSTER*, file server *FS01*, role accounts such as *QC-Leitung* or *Labor Mitarbeitende 01* instead of names of people). Start `Zutritt.exe --demo` to try every page without scanning anything; the demo uses a temporary database that is deleted when you close the window. The screenshots follow GitHub's light or dark theme; Zutritt itself follows the Windows setting.

## Start and navigate

Start Zutritt from the Start menu or by running `Zutritt.exe` without arguments. `Zutritt.exe --db <file>` opens the window with another database, such as that of a scheduled task. The window has a navigation bar on the left:

| Page | Meaning | Shortcut | What it answers |
|---|---|---|---|
| *Übersicht* | Overview | <kbd>Ctrl</kbd>+<kbd>1</kbd> | Start a scan, see the result at a glance, open earlier runs |
| *Befunde* | Findings | <kbd>Ctrl</kbd>+<kbd>2</kbd> | What is risky, why, and what to do |
| *Ordner* | Folders | <kbd>Ctrl</kbd>+<kbd>3</kbd> | *Wer darf hier rein?* – who can get in here? |
| *Personen* | People | <kbd>Ctrl</kbd>+<kbd>4</kbd> | *Wo darf jemand überall hin?* – where can someone go? |
| *Vergleich* | Comparison | <kbd>Ctrl</kbd>+<kbd>5</kbd> | What changed since an earlier run? |
| *Bericht* | Report | <kbd>Ctrl</kbd>+<kbd>6</kbd> | Save the Excel or PDF report |
| *Info* | About | <kbd>Ctrl</kbd>+<kbd>7</kbd> | Version and build, licences, help and links, diagnostics package, database location, command line |

<kbd>Ctrl</kbd>+<kbd>F</kbd> jumps to the search box of the current page. Above the navigation, a card shows the run that is loaded (*Kein Lauf geladen* = no run loaded); next to *Befunde* a badge shows the number of findings. <kbd>Ctrl</kbd>+<kbd>C</kbd> copies the selected row of any table, columns separated by tabs, ready for Excel; accounts are copied with their full name (`DOMAIN\name`).

All pages show the **loaded run**. A run is one completed scan; it is saved and can be reopened at any time.

## Übersicht – scan and runs

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/overview-dark.png">
  <img alt="Übersicht: result banner for \\FS01 with buttons “Befunde ansehen” and “Änderungen ansehen”, eight tiles with counts, and the form “Neuer Scan” with targets, options and “Scan starten”; above the form the button “Einstellungen des geladenen Laufs übernehmen”." src="assets/screenshots/overview-light.png" width="900">
</picture>

### Start a scan – *Neuer Scan*

1. Enter the targets under *Ziele – eines pro Zeile* (targets, one per line):

   | Target | Scans |
   |---|---|
   | `\\server\share` or `\\server\share\folder` | that share or a folder in it |
   | `\\server` | all disk shares of the server |
   | `D:\Data` | a local folder (or a whole drive with `D:`) |
   | `.` | all disk shares of this PC, through their local paths |

   *Ordner wählen …* (choose folder) adds local folders through a dialog, *Freigaben dieses Rechners* (shares of this PC) adds `.`.
2. Choose the options (*Optionen*):

   | Option | Meaning | Default |
   |---|---|---|
   | *Dateien einbeziehen* | Also record **files** with their own permissions. Takes considerably longer. | off |
   | *Gruppen bis zur Person auflösen* | Resolve local and – if reachable – Active Directory groups down to individual accounts. Without it, only accounts entered directly in ACLs appear as people. | on |
   | *Admin-Freigaben überspringen* | Skip `C$`, `ADMIN$`, `IPC$`, `print$` and other shares ending in `$`. | on |
   | *Maximale Tiefe* | Check at most this many levels below each target; *leer = unbegrenzt* (empty = unlimited). | empty |
   | *Ausnahme gilt als tief ab Ebene* | From which depth a broken inheritance counts as a *tief versteckte Ausnahme* (finding [ZT06](rules.md#zt06--deeply-hidden-exception)). | 3 |

   When Zutritt starts, the form already holds the targets and options of your newest run, so that a regular review checks the same things as last time. To repeat another run, open it and click *Einstellungen des geladenen Laufs übernehmen* (use the settings of the loaded run) above the form, or select it under *Letzte Läufe* and click *Einstellungen übernehmen* (use settings). Both fill in the form, replacing what is there; the scan only starts when you click *Scan starten*. The same targets and options are what the automatic comparison needs: with a target forgotten there is none, with other options it covers only what both runs checked (*Umfang weicht ab*).
3. Click **Scan starten**. A progress card shows the phase (*Ziele*, *Ordner*, *Konten*, *Befunde* – targets, folders, accounts, findings), the current path and the counts *Ordner gezählt* (folders counted), *mit eigenen Rechten* (with their own permissions) and *Fehler* (errors). *Abbrechen* cancels while targets, folders and accounts are processed; a cancelled scan is not saved. Once the findings are being evaluated, the scan is completed and saved.

When the scan finishes, Zutritt saves the run and immediately compares it with the **previous run with the same targets**, if there is one. The message at the end is green only if everything worked; targets that could not be checked, a run that could not be saved or a failed comparison turn it into a warning that stays until you close it.

> [!NOTE]
> *Es wird nur gelesen – an Rechten und Dateien ändert Zutritt nichts.* – Only reading takes place; Zutritt changes no permissions and no files.

### The result

The banner names the targets, the time, the duration, who scanned on which PC, and – with a comparison – how many findings are new or resolved and how many access changes, ACL and folder changes there are. *Befunde ansehen* opens the findings, *Änderungen ansehen* the comparison.

| Tile | Meaning |
|---|---|
| *Ordner geprüft* | Folders checked (all of them, plus files with *Dateien einbeziehen*) |
| *mit eigenen Rechten* | Folders stored because they have their own permissions, including the roots – see [what gets stored](how-it-works.md#what-gets-stored). Files, folders whose permissions could not be read, and folders that are stored only because of a read error but merely inherit are not included; the command line and the reports give the same number |
| *Personen* | User accounts that appear in the run |
| *nicht lesbar* | Folders or targets that could not be read |
| *Befunde Hoch / Mittel / Niedrig*, *Hinweise (Info)* | Findings per severity: high, medium, low, info |

### Earlier runs – *Letzte Läufe*

Below the form, the list of saved runs shows *Datum*, *Ziele*, *Ordner*, *Befunde* and *Gescannt von* (scanned by). Double-click a run or press <kbd>Enter</kbd> to open it (*Öffnen*); <kbd>Del</kbd> deletes it after a confirmation (*Lauf löschen*); *Einstellungen übernehmen* takes its targets and options into the form for a new scan. Opening a run also compares it with its predecessor.

## Befunde – findings

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/findings-dark.png">
  <img alt="Befunde: chips for the severities Hoch, Mittel, Niedrig and Info with their counts, a rule filter and a search box; the list grouped by severity; on the right the detail of a ZT01 finding with path, account, “Warum ist das wichtig?”, “Empfehlung” and “Ordner anzeigen”." src="assets/screenshots/findings-light.png" width="900">
</picture>

- **Filter:** the chips *Hoch*, *Mittel*, *Niedrig*, *Info* switch severities on and off; *Alle Regeln* filters by rule; the search box (*Pfad, Konto oder Text*) searches path, account and message.
- **List:** grouped by severity, with *Regel* (rule), *Titel*, *Pfad* (path) and *Konto* (account).
- **Detail:** the finding's message, the path, the account with its type (e.g. *Bekanntes Konto* = well-known account, *deaktiviert* = disabled, *Konto existiert nicht mehr* = account no longer exists, shown for orphaned SIDs), then ***Warum ist das wichtig?*** (why it matters) and ***Empfehlung*** (recommendation).
- ***Ordner anzeigen*** (show folder) – or a double-click on the row – opens the folder on the *Ordner* page.

What each rule means: [Rules reference](rules.md).

## Ordner – folders

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/folders-dark.png">
  <img alt="Ordner: folder tree of \\FS01\Labor and \\FS01\Produktion with markers; on the right the folder QC with chips for share, owner, broken inheritance and level, and the tab “Wer darf hier rein (3)” listing the three accounts IT-Administration, QC-Leitung and QC Mitarbeitende 01 with the effective right over the share, the NTFS right and groups." src="assets/screenshots/folders-light.png" width="900">
</picture>

**The tree** contains the targets and every folder Zutritt stored – the folders with their own permissions. Levels in between appear grey (*grau: ohne eigene Rechte* – grey: no permissions of their own); they inherit unchanged from the nearest stored folder above. *Ordner suchen* filters the tree. The markers:

| Marker | Meaning |
|---|---|
| Padlock | *Vererbung unterbrochen* – inheritance is switched off |
| Folder with arrow | *Vererbung weicht ab* – inherited entries do not match the parent, probably moved ([ZT14](rules.md#zt14--permissions-differ-from-inheritance)) |
| Coloured dot | *Befund* – at least one finding; the colour shows the worst severity |
| Red exclamation mark | *nicht lesbar* – could not be read |

**The detail** of a folder shows chips for the share it is reached through (*Freigabe*), the owner (*Besitzer*), the inheritance state and the level (*Ebene*), and three tabs:

- ***Einträge*** (entries) – every ACE with *Konto* (account), *Art* (type), *Recht* (right), *Herkunft* (origin: *explizit* or *geerbt* = inherited) and *Gilt für* (applies to), in the words of the Windows dialog, e.g. *Diesen Ordner, Unterordner und Dateien*.
- ***Wer darf hier rein*** (who can get in here) – every person with effective access: *Freigabe* is the effective right when the folder is accessed through the share – the stricter of share permission and NTFS permission (*keine Freigabe* = not under a share, *nicht lesbar* = share permissions unreadable); *NTFS* is the right from the NTFS permissions alone; and *Über Gruppen* the group chain it comes through (*direkt berechtigt* = granted directly). A hint marks access reduced by a deny entry or a disabled account. If a broad group such as *Jeder* (Everyone) has access, a notice above the table says so (*Außerdem berechtigt: …*) – then practically every signed-in person can get in, including people not listed individually. A second notice names groups whose members could not be read (for example from a trusted domain, or on a server that does not disclose them) and accounts that could not be resolved, with their right: the people behind them are missing from the list. If the run did not resolve groups, it names every group with access. If the folder's permissions were read but not its contents, a notice says so; the list then applies to the permissions that were read.
- ***Befunde*** – the findings for this folder, with *Schwere*, *Regel* and *Befund*.

### A moved folder

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/folders-moved-dark.png">
  <img alt="Ordner: the folder \\FS01\QM\SOPs\Labormethoden marked “Vererbung weicht ab”; all three entries are inherited, among them “Labor-Alle” with “Ändern”, which does not come from the parent folder." src="assets/screenshots/folders-moved-light.png" width="900">
</picture>

*Labormethoden* only has inherited entries – yet it is marked *Vererbung weicht ab*. The group *Labor-Alle* inherits *Ändern* (modify) here although the parent *SOPs* does not grant it: the folder was moved within the drive and kept the inherited rights of its old location. The finding [ZT14](rules.md#zt14--permissions-differ-from-inheritance) names the accounts that do not come from the parent.

## Personen – people

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/people-dark.png">
  <img alt="Personen: list of role accounts such as “Labor Mitarbeitende 01” and “Produktionsleitung” with folder counts and a “deaktiviert” tag; on the right the account QC-Leitung (MUSTER\qc.leitung) with account type, SID, group memberships and the table of folders with right and group chain." src="assets/screenshots/people-light.png" width="900">
</picture>

- **The list** contains every user account that appears in the run – in an ACL or as a member of a resolved group – with the number of folders it can access and a *deaktiviert* (disabled) tag. Search with *Name oder Konto suchen*. The caption counts people and disabled accounts; a line below it says for how many groups the members could not be read – people in them are missing here.
- **The detail** shows the account type (*Domänenkonto* or *Lokales Konto*), the SID, ***Mitglied in*** (member of, including nested groups and implicit ones like *Jeder* and *Authentifizierte Benutzer*) and ***Zugriff auf N Ordner*** (access to N folders) with *Pfad*, *Recht* and *Über Gruppen*. A chain like *QC-Team › Labor-Alle* means: member of *QC-Team*, which is a member of *Labor-Alle*, which has the entry.

A double-click on a row, or <kbd>Enter</kbd>, opens the folder on the *Ordner* page. The table lists stored folders; subfolders without permissions of their own inherit the same right (*Ordner mit eigenen Rechten – Unterordner ohne eigene Rechte erben davon*).

## Vergleich – comparison

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/comparison-dark.png">
  <img alt="Vergleich: “Verglichen mit” the run of seven days earlier; five tiles for new findings, resolved findings, access changes, ACL and folder changes and memberships; the list of the new findings." src="assets/screenshots/comparison-light.png" width="900">
</picture>

*Verglichen mit* (compared with) preselects the previous run with the same targets; you can choose any earlier run instead. If that run had different targets, a warning says that differences may come from that. A warning also names how many findings and folders of the older run the newer one could not check – they do not count as resolved ([details](how-it-works.md#comparison)); the reports list them as *Nicht geprüft*. The tiles select the list below:

| Tile | Lists |
|---|---|
| *Neue Befunde* | findings that are new in the loaded run |
| *Behobene Befunde* | findings that are gone |
| *Zugriffsänderungen* | people who can now access a folder with more or fewer rights (*Richtung*, *Vorher*, *Nachher* – direction, before, after) |
| *ACL- und Ordneränderungen* | ACL entries added, removed or changed, share permissions (*Freigabe: …* in *Vorher* and *Nachher*), new and removed shares, and folders that gained or lost permissions of their own (*Eigene Rechte neu* / *Eigene Rechte entfallen*) |
| *Mitgliedschaften* | group memberships added or removed |

A double-click on a finding, an access change or an ACL change, or <kbd>Enter</kbd>, opens the folder on the *Ordner* page. If the loaded run no longer contains it, the nearest folder above is shown.

How the comparison works: [How it works › Comparison](how-it-works.md#comparison).

## Bericht – report

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/report-dark.png">
  <img alt="Bericht: “Bericht für \\FS01” with a suggested file name, buttons “Excel-Bericht speichern …” and “PDF-Bericht speichern …”, the switch “Änderungen seit dem letzten Lauf aufnehmen”, and a preview of the sign-off block." src="assets/screenshots/report-light.png" width="900">
</picture>

- ***Excel-Bericht speichern …*** – the workbook to work with: every finding, every ACE, every person's access, with filters.
- ***PDF-Bericht speichern …*** – the document to file and sign, ending with the sign-off block (*Abzeichnen*).
- ***Änderungen seit dem letzten Lauf aufnehmen*** (include changes since the last run) adds the comparison currently selected on *Vergleich* as its own section. Without an earlier run the switch has nothing to include.

The file name is suggested as `Zutritt-Bericht-<target>-<date>`. After saving, *Öffnen* opens the file and *Im Ordner zeigen* shows it in Explorer. What the reports contain: [Reports](excel-and-pdf.md).

## Info

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/about-dark.png">
  <img alt="Info: Zutritt with version, build and .NET version, © 2026 ICT Baden GmbH · MIT-Lizenz; the database path with “Andere Datenbank öffnen …” and “Ordner öffnen”; the card “Nur lesend, Daten bleiben hier” with the sentence that the software sends no data to ICT Baden; the card “Sprache” with “Wie Windows (Deutsch)”; under Lizenz the cards “MIT-Lizenz” with “Lizenztext anzeigen” and “Drittanbieter-Lizenzen”; under Hilfe und Links “Hilfe &amp; Support”." src="assets/screenshots/about-light.png" width="900">
</picture>

From top to bottom:

| Card | Shows or does |
|---|---|
| *Zutritt* | Version, build (commit) and .NET version, e.g. *Version 0.1.0 · Build abc1234*; *© 2026 ICT Baden GmbH · MIT-Lizenz*. |
| *Datenbank* | Where the run history is (`%LocalAppData%\Zutritt\zutritt.db`, in the demo a temporary file); *Ordner öffnen* opens the folder. *Andere Datenbank öffnen …* (open another database) shows the runs of another file in a second window, for example those of a scheduled task; its title bar carries the file name ([Command line › Opening another database](command-line.md#opening-another-database)). |
| *Nur lesend, Daten bleiben hier* | Zutritt changes nothing – and *Diese Software sendet keine Daten an ICT-Baden* (sends no data to ICT Baden). |
| *Sprache* | The language of window, command line and reports: *Wie Windows* (*Vorgabe für diesen Rechner* if an administrator preset a language for all users) or one of the five languages; takes effect at the next start ([Languages](#languages)). |
| *MIT-Lizenz* › *Lizenztext anzeigen* | The licence text of Zutritt in a window. |
| *Drittanbieter-Lizenzen* › *Anzeigen* | `THIRD-PARTY-NOTICES.txt`: every library Zutritt contains, with version, source, copyright and licence text. Built into the program, so it works for the single `Zutritt.exe` as well. |
| *Hilfe & Support* | Opens [SUPPORT.md](../SUPPORT.md): free help on GitHub, guaranteed help with a support contract. |
| *Diagnosepaket erstellen* | Saves a ZIP with version, system details and the log of the last 7 days for a support request. *Ohne Namen und Adressen* (without names and addresses, on by default) replaces computer, account and server names, paths, SIDs and addresses. No runs, no reports. Details: [Data & privacy › Diagnostics package](data-and-privacy.md#diagnostics-package-and-support). |
| *Quellcode (GitHub)*, *Datenschutz*, *Impressum*, *Webseite* | Links to the repository, to the privacy notice of Zutritt on the ICT Baden website (`https://ict-baden.de/datenschutz/zutritt/`; the details are in [Data & privacy](data-and-privacy.md)), to the Impressum of ICT Baden and to the Zutritt product page. |
| *Befehlszeile und geplante Aufgaben* | An example for a weekly scheduled task and the exit codes; `Zutritt.exe --info` prints the same details as text. |
| *Tastatur* | The keyboard shortcuts. |

Links open in your browser only when you click them, and only `http`/`https` addresses are opened.

## Glossary

Terms you meet on every page and in the reports:

| German | English | Notes |
|---|---|---|
| *Lauf* | run | one completed scan, saved with an ID |
| *Ziel* | target | share, server, folder or `.` |
| *Befund* | finding | result of a [rule](rules.md) |
| *Schwere: Hoch / Mittel / Niedrig / Info* | severity: high / medium / low / info | |
| *eigene Rechte* | own permissions | explicit entries, broken or differing inheritance |
| *Vererbung unterbrochen / weicht ab* | inheritance broken / differs | |
| *Freigabe* | share | |
| *Besitzer* | owner | |
| *Kein Zugriff · Auflisten · Lesen · Schreiben · Ändern · Vollzugriff* | no access · list · read · write · modify · full control | the rights levels, see [How it works](how-it-works.md#rights-levels) |
| *Erlauben / Verweigern* | allow / deny | |
| *explizit / geerbt* | explicit / inherited | |
| *Jeder* | Everyone | |
| *Authentifizierte Benutzer* | Authenticated Users | |
| *Domänen-Benutzer* | Domain Users | |
| *VORDEFINIERT\\…* | BUILTIN\\… | e.g. *VORDEFINIERT\\Administratoren* |
| *NT-AUTORITÄT\\…* | NT AUTHORITY\\… | e.g. *NT-AUTORITÄT\\SYSTEM* |
| *ERSTELLER-BESITZER* | CREATOR OWNER | |
| *Verwaist / Unbekannt* | orphaned / unknown | see [identities](how-it-works.md#identities) |
| *Abzeichnen* | sign off | |

For well-known accounts – *Jeder*, *VORDEFINIERT\…*, *NT-AUTORITÄT\…* – Zutritt uses the names in the language of the interface (German above), so reports do not depend on the language of the scanning Windows. Domain groups keep the name they have in Active Directory.

## Languages

The window, the command-line output and the reports are available in **English, German, Spanish, French and Chinese (simplified)**. Spanish, French and Chinese are machine translations that have not been reviewed by native speakers yet; the language selection marks them, e.g. *Español (traducción automática)*. The names of Windows accounts in those languages (e.g. *Tout le monde*, *Usuarios autentificados*) follow localized Windows; where Windows keeps the English name (Chinese Windows mostly does), Zutritt does too.

| How | Where | Wins over |
|---|---|---|
| Environment variable `ZUTRITT_LANGUAGE` = `en`, `de`, `es`, `fr` or `zh-Hans` | scripts, scheduled tasks | everything |
| *Info* › *Sprache* (*Language*) | per user, saved in `%LocalAppData%\Zutritt\settings.json` | preset, Windows |
| Preset for all users: `%ProgramData%\Zutritt\settings.json` with `{ "language": "de" }` | distribution via GPO or Intune | Windows |
| Display language of Windows | – | – (English if Windows uses another language) |

A change takes effect at the next start. Numbers and dates always follow the regional format of Windows. Texts stored with a run – finding messages and read errors – stay in the language the run was made in. Error messages end with a code such as *ZUT-0203* in every language ([Error codes](error-codes.md)).

---

<p align="center"><sub>
<a href="installation.md">Installation</a> · <b>Using the app</b> · <a href="command-line.md">Command line</a> · <a href="rules.md">Rules</a> · <a href="how-it-works.md">How it works</a> · <a href="excel-and-pdf.md">Excel &amp; PDF</a> · <a href="data-and-privacy.md">Data &amp; privacy</a> · <a href="limitations.md">Limitations</a> · <a href="development.md">Development</a><br>
<a href="../README.md">← Back to Zutritt</a>
</sub></p>
