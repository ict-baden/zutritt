// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;

// Windows-DLLs (netapi32, dwmapi …) nur aus System32 laden. Ohne diese Vorgabe sucht .NET zuerst neben dem Programm: Eine DLL
// dieses Namens im Download-Ordner liefe mit den Rechten dessen, der Zutritt.exe dort startet – oft eines Administrators.
// Gilt nur für die eigenen Aufrufe dieser Assembly, nicht für WPF, und nicht im Programmordner der MSI (dort liegt die
// Runtime neben der Exe, .NET sieht dann immer zuerst dort nach) – in den schreiben nur Administratoren.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
