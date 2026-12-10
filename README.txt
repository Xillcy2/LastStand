LAST STAND - a code mod for Meitou (Kenshi)
============================================

Your last survivor doesn't have to die.

When the last living person of yours takes the blow, bleeds out, starves or is being eaten alive, they collapse at
death's door instead and the game pauses with a question:

    WANDERER HAS FALLEN
    Bleeding out.
    Wake up in   <  Squin  >     town with a bar, 2.4 km, Shek Kingdom
    [ Wake up in Squin ]   [ Let them die ]

  Wake up in ...  A stranger carries them to that town. They wake up healed (lost limbs back), fed if they
                  were starving, standing and with their fight forgotten. Their animals nearby come along.
  Let them die    They die as the game meant them to.

Step through the safe towns with < and > (or the Left and Right keys); Enter wakes them up.

Safe means: a town or village standing and held by a faction that isn't hostile to you, where they have no
bounty, and whose people don't attack their race on sight (the Holy Nation and non-humans, any mod's faction
the same way). Towns on your map come first, the nearest with a bar first, and not the town they fell in while there is a
farther one.


WHAT IS NEW IN 3.1
------------------
- Works on Meitou 0.27.0: there (and on the late 0.26.3 nightlies) the pause and the camera were off ("no pause or
  camera"), because the game moved its once-a-frame world update. Last Stand now follows it.
- One build for the newest Meitou (LastStand.dll); the extra files for old Meitou versions are gone, and so is the
  old LastStand.settings.json (settings are on Esc > Settings > Mod settings).


WHAT IS NEW IN 3.0
------------------
- The question pauses the game and carries on when you answer (setting).
- Choose the town in the box; the nearest safe town is offered first (or a random one, or your own outpost).
- Safer towns: no destroyed or taken-over towns, no towns with a bounty on you, no towns that hate your race.
- The camera goes to them when they fall and flies with them to the town.
- It works in both interface modes (Meitou and the classic Kenshi look).
- If your last two die at the same instant, one of them is still saved.
- Being eaten alive, starving and carried-off survivors are handled properly.
- If someone patches them up before you answer, the question closes by itself.
- Optional price: the medic keeps a share of your cats, and what they carried stays where they fell.
- Settings are on the game's own Esc > Settings > Mod settings page.
- F10 -> "Last stand: make the protected person fall" opens the box without a fight, to try it.


SETTINGS (Esc > Settings > Mod settings > Last Stand)
-----------------------------------------------------
  Last Stand                     On / Off.
  When your last person falls    Ask me / Respawn at once.
  Pause while asking             The game pauses while the box is open.
  Wake up in                     The nearest safe town / A random safe town / Your own outpost.
  Towns on your map first        Only towns you have found, while there is one.
  Respawns per playthrough       0 = no limit. Saved with your game; once used up, death is final.
  Medic's fee                    0-100 % of your cats.
  Belongings stay where they     What they carried (not what they wear) is left on the ground where they fell.
  fell
  Restore lost limbs             A respawn also gives back cut-off arms and legs.
  Animals come along             Your animals within 300 m wake up beside them.
  Camera follows                 The camera goes to them when they fall and to the town.


REQUIREMENTS
------------
- Needs the newest Meitou (built and tested on 0.27.0; needs 0.27.0 or newer).
- Changes no game data: works with any mod list (UWE, Kaizo, ...).


INSTALL
-------
1. Close the Meitou launcher completely (an open launcher drops new mods from the list when you press Play).
2. Copy the LastStand folder into <Steam>\steamapps\common\Kenshi\mods\
3. Tick LastStand in the launcher's mod list (code mods go last) and allow its code when asked.

The log (%LOCALAPPDATA%\Meitou\versions\<version>\log.txt) shows "LastStand: ready: ..." when it works, and a
line each time it catches a death or rescues someone. F10 -> "Last stand: status" says who it protects.


FILES
-----
  LastStand.dll           the mod's code
  meitou.json             tells Meitou this is a code mod
  LastStand.mod           an empty data file
  README.txt              this file
