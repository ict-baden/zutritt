# SPDX-License-Identifier: MIT
"""Soll der Nachtlauf „latest“ neu bauen, weil es eine neuere .NET-Laufzeit gibt?

MSI und Zutritt.exe bringen die Laufzeit mit. Ein Sicherheitsupdate von .NET kommt also erst mit dem nächsten Build zu den
Anwendern – und ohne neuen Commit gab es keinen: „latest“ blieb nach dem Update vom 2026-12-08 bei 10.0.15 stehen.

Aufruf: runtime-update.py <Stückliste von latest> <releases-index.json von .NET>
            gibt „true“ oder „false“ aus, die Begründung auf stderr. Lässt sich etwas nicht lesen: „false“, der Lauf
            entscheidet dann wie ohne diese Prüfung.
        runtime-update.py --selftest
"""
import datetime
import json
import re
import sys

RUNTIME = "Microsoft.NETCore.App.Runtime."

# Ein Build bis so viele Tage nach dem Update kann noch die alte Laufzeit bekommen haben (SDK auf dem Runner). Ist er jünger
# und trotzdem alt, hilft ein weiterer Build nicht – ohne diese Grenze liefe dann jede Nacht ein voller.
GRACE = datetime.timedelta(days=3)


def number(version):
    """10.0.16 → (10, 0, 16); Vorabversionen zählen nicht."""
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise ValueError(f"unerwartete Version {version!r}")
    return tuple(int(part) for part in version.split("."))


def decide(sbom, index):
    """(neu bauen?, Begründung) aus dem Text der Stückliste und dem Text von releases-index.json."""
    try:
        bom = json.loads(sbom)
        shipped = next(c["version"] for c in bom["components"] if c["name"].startswith(RUNTIME))
        built = datetime.date.fromisoformat(bom["metadata"]["timestamp"][:10])
        channel = ".".join(shipped.split(".")[:2])
        entry = next(e for e in json.loads(index)["releases-index"] if e["channel-version"] == channel)
        latest = entry["latest-runtime"]
        released = datetime.date.fromisoformat(entry["latest-release-date"])
        newer = number(latest) > number(shipped)
    except (ValueError, KeyError, TypeError, AttributeError, StopIteration) as e:
        return False, f"Laufzeit nicht vergleichbar ({type(e).__name__}: {e})"
    if not newer:
        return False, f"Laufzeit {shipped} ist aktuell"
    if built > released + GRACE:
        return False, (f"::warning::Laufzeit {latest} ist seit {released} da, der Build vom {built} enthält trotzdem {shipped} – "
                       "ein weiterer Build hilft nicht, SDK-Version prüfen")
    return True, f"Laufzeit {latest} vom {released} löst {shipped} ab"


def selftest():
    def sbom(version, built="2026-11-26"):
        return json.dumps({"metadata": {"timestamp": f"{built}T03:12:00Z"}, "components": [
            {"name": "Microsoft.Data.Sqlite", "version": "10.0.99"}, {"name": RUNTIME + "win-x64", "version": version}]})

    index = json.dumps({"releases-index": [
        {"channel-version": "11.0", "latest-runtime": "11.0.1", "latest-release-date": "2026-12-08"},
        {"channel-version": "10.0", "latest-runtime": "10.0.16", "latest-release-date": "2026-12-08"}]})
    cases = [
        ("gleiche Version", sbom("10.0.16"), index, False),
        ("Update da", sbom("10.0.15"), index, True),
        ("als Zahl verglichen, nicht als Text", sbom("10.0.9"), index, True),
        ("neuer als der Index", sbom("10.0.17"), index, False),
        ("am Tag nach dem Update noch mit alter Laufzeit gebaut", sbom("10.0.15", "2026-12-09"), index, True),
        ("lange nach dem Update mit alter Laufzeit gebaut", sbom("10.0.15", "2026-12-20"), index, False),
        ("Kanal fehlt im Index", sbom("9.0.1"), index, False),
        ("Vorabversion", sbom("10.0.0-rc.1"), index, False),
        ("Stückliste ohne Laufzeit", json.dumps({"metadata": {"timestamp": "2026-11-26"}, "components": []}), index, False),
        ("leere Stückliste", "", index, False),
        ("Fehlerseite statt Index", sbom("10.0.15"), "<html>502</html>", False),
        ("unerwarteter Aufbau", sbom("10.0.15"), "[]", False),
    ]
    failed = 0
    for name, bom, releases, expected in cases:
        actual, reason = decide(bom, releases)
        if actual != expected:
            failed += 1
            print(f"::error::runtime-update.py, {name}: {actual} statt {expected} ({reason})")
    print(f"runtime-update.py: {len(cases)} Fälle, {failed} Fehler")
    return 1 if failed else 0


def read(path):
    try:
        with open(path, encoding="utf-8") as f:
            return f.read()
    except (OSError, UnicodeDecodeError):
        return ""


if __name__ == "__main__":
    if sys.argv[1:] == ["--selftest"]:
        sys.exit(selftest())
    rebuild, why = decide(read(sys.argv[1]), read(sys.argv[2]))
    print(why, file=sys.stderr)
    print("true" if rebuild else "false")
