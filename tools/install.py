"""Installs Last Stand into Kenshi\\mods\\LastStand, and optionally writes the shareable zip.

Copies every file the mod ships: the package in dist/ (DIST: the LastStand.dll entry, LastStand.Classic.dll and LastStand.Modern.dll, the
Meitou.Modding.dll shim and meitou.json, written by MeitouMods/_dual/package.py; one package for both game layouts) and SHIPPED from the source
folder, and removes what earlier versions shipped and this one no longer reads (RETIRED: the settings schema would make the Mod Settings mod show
a second, dead Last Stand page). The settings are on the game's Settings > Mod settings page now (kept in meitou.user.json); a
LastStand.settings.json left by an earlier version is left alone (the mod says in the log if it held anything but the defaults). Refuses while the
game runs (it holds the DLLs open). Does not touch mods.cfg or meitou.user.json.

    python3 tools/install.py                   # into the Kenshi folder the Meitou launcher uses (launcher.json), from WSL or Windows
    python3 tools/install.py --kenshi PATH     # another Kenshi folder
    python3 tools/install.py --zip PATH.zip    # also write the shareable zip (a LastStand folder with the same files)
Package first: python3 ../_dual/package.py LastStand   (from the source folder; builds both layouts into dist/)
"""
import argparse, json, os, pathlib, shutil, subprocess, sys, zipfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
DIST = ROOT / "dist"
PACKAGE = ["LastStand.dll", "LastStand.Classic.dll", "LastStand.Modern.dll", "Meitou.Modding.dll", "meitou.json"]
SHIPPED = ["LastStand.mod", "README.txt"]
RETIRED = ["settings.schema.json", "LastStand.cs"]


def windows_path(path: str) -> pathlib.Path:
    """A Windows path as this Python sees it (E:\\x -> /mnt/e/x under WSL)."""
    if os.name == "nt" or len(path) < 2 or path[1] != ":":
        return pathlib.Path(path)
    return pathlib.Path("/mnt") / path[0].lower() / path[3:].replace("\\", "/")


def launcher_folder() -> pathlib.Path | None:
    candidates = []
    if os.environ.get("LOCALAPPDATA"):
        candidates.append(pathlib.Path(os.environ["LOCALAPPDATA"]) / "Meitou")
    candidates += sorted(pathlib.Path("/mnt/c/Users").glob("*/AppData/Local/Meitou")) if pathlib.Path("/mnt/c/Users").exists() else []
    return next((c for c in candidates if (c / "launcher.json").exists()), None)


def kenshi_folder() -> pathlib.Path:
    folder = launcher_folder()
    if folder is None:
        sys.exit("Meitou's launcher.json not found: pass --kenshi")
    path = json.loads((folder / "launcher.json").read_text(encoding="utf-8-sig")).get("KenshiPath")
    if not path:
        sys.exit("launcher.json has no KenshiPath: pass --kenshi")
    return windows_path(path)


def game_running() -> bool:
    tasklist = "tasklist" if os.name == "nt" else "/mnt/c/Windows/System32/tasklist.exe"
    try:
        out = subprocess.run([tasklist], capture_output=True, text=True, check=True).stdout.lower()
    except (OSError, subprocess.CalledProcessError):
        return False
    return "meitouclient.exe" in out


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--kenshi", help="the Kenshi folder (default: the launcher's)")
    parser.add_argument("--zip", help="also write the shareable zip here")
    args = parser.parse_args()
    missing = [f for f in PACKAGE if not (DIST / f).exists()]
    if missing:
        sys.exit(f"missing from {DIST}: {', '.join(missing)}: package first (python3 ../_dual/package.py LastStand)")
    missing = [f for f in SHIPPED if not (ROOT / f).exists()]
    if missing:
        sys.exit(f"missing from the source folder: {', '.join(missing)}")
    if game_running():
        sys.exit("the game is running: close it first (it holds the LastStand DLLs open)")

    target = (windows_path(args.kenshi) if args.kenshi else kenshi_folder()) / "mods" / "LastStand"
    target.mkdir(parents=True, exist_ok=True)
    for f in PACKAGE:
        shutil.copy2(DIST / f, target / f)
    for f in SHIPPED:
        shutil.copy2(ROOT / f, target / f)
    removed = [f for f in RETIRED if (target / f).exists()]
    for f in removed:
        (target / f).unlink()
    print(f"installed into {target} ({len(PACKAGE) + len(SHIPPED)} files{'; removed ' + ', '.join(removed) if removed else ''})")

    if args.zip:
        zip_path = windows_path(args.zip)
        with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
            for f in PACKAGE:
                z.write(DIST / f, f"LastStand/{f}")
            for f in SHIPPED:
                z.write(ROOT / f, f"LastStand/{f}")
        print(f"wrote {zip_path}")


if __name__ == "__main__":
    main()
