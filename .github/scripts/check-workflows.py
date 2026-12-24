# SPDX-License-Identifier: MIT
"""Prüft die Workflows auf Regeln, deren Bruch sonst niemandem auffällt. Läuft im Job „linux“ bei jedem Push und PR.

1. Jede Action ist auf einen Commit festgelegt, mit der Version als Kommentar (uses: owner/repo@<40 Hexzeichen> # v1.2.3).
   Ein Tag wie @v7 lässt sich verschieben; der Job „windows“ darf Releases schreiben und Herkunftsnachweise ausstellen.
   Dependabot hält Commit und Kommentar aktuell.
2. actions/checkout lässt das Token nicht in .git zurück (persist-credentials: false), wo es jeder spätere Schritt lesen kann.
3. Jeder Job hat timeout-minutes, sonst läuft ein hängender Schritt bis zu sechs Stunden.

Aufruf: check-workflows.py [ordner] – Vorgabe .github/workflows. Exitcode = Anzahl der Fehler (höchstens 255).
"""
import glob
import os
import re
import sys

import yaml

PINNED = re.compile(r"^[\w.-]+/[\w./-]+@[0-9a-f]{40}$")
USES_LINE = re.compile(r"^\s*(?:-\s+)?uses:\s*(?P<action>\S+)(?P<rest>.*)$")
VERSION_COMMENT = re.compile(r"^\s+# v\d+(\.\d+)*\s*$")

root = sys.argv[1] if len(sys.argv) > 1 else ".github/workflows"
errors = []
actions = 0


def error(path, message, line=None):
    where = f"file={path}" + (f",line={line}" if line else "")
    errors.append(message)
    print(f"::error {where}::{message}")


paths = sorted(glob.glob(os.path.join(root, "*.yml")) + glob.glob(os.path.join(root, "*.yaml")))
if not paths:
    error(root, "keine Workflows gefunden")
for path in paths:
    with open(path, encoding="utf-8") as f:
        text = f.read()

    listed = 0
    for number, line in enumerate(text.splitlines(), 1):
        match = USES_LINE.match(line)
        if not match:
            continue
        listed += 1
        action = match["action"].strip("'\"")
        if action.startswith("./"):  # eigene Action im selben Commit
            continue
        if not PINNED.match(action):
            error(path, f"{action} ist nicht auf einen Commit festgelegt (40 Hexzeichen nach dem @)", number)
        elif not VERSION_COMMENT.match(match["rest"]):
            error(path, f"{action}: Version als Kommentar fehlt (# v1.2.3)", number)

    used = 0
    for name, job in (yaml.safe_load(text).get("jobs") or {}).items():
        used += "uses" in job  # wiederverwendbarer Workflow; dort steht auch die Zeitgrenze
        if "uses" not in job and "timeout-minutes" not in job:
            error(path, f"Job {name} hat keine Zeitgrenze (timeout-minutes)")
        for step in job.get("steps") or []:
            if "uses" not in step:
                continue
            used += 1
            if step["uses"].startswith("actions/checkout@") and (step.get("with") or {}).get("persist-credentials") is not False:
                error(path, f"Job {name}: actions/checkout ohne persist-credentials: false")
    # Fängt Schreibweisen ab, die die Zeilenprüfung nicht kennt, etwa { uses: … } in einer Zeile
    if used != listed:
        error(path, f"{used} Actions im Workflow, aber nur {listed} eigene Zeilen „uses: …“ gefunden")
    actions += used

print(f"Workflows: {len(paths)} Dateien, {actions} Actions, {len(errors)} Fehler")
sys.exit(min(len(errors), 255))
