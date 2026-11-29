# AI Control - Fully Autonomous Combat Companions v0.5.50

Everything since v0.3.70. Both turn-based and real-time combat, unless noted.

## Highlights

- **Your orders.**
  - Turn-based: while AI Control decides a character's turns, your clicks and action-bar orders for that character are
    ignored. Switch its AI off to command it yourself.
  - Real time: AI Control stands aside while your order runs, and for one decision interval after it ends.
- **Grapples.**
  - A holder weighs its own danger and the turn it loses before keeping a hold.
  - Casting while grappled pays the game's concentration check.
  - An enemy that grapples or swallows an ally is a better target: killing it frees the ally. Shoving it with Bull Rush
    frees a grappled ally.
- **Enemies that explode on death.** Their death blast is counted against killing them near the party. When no other
  useful action is left, the least harmful finishing blow is still taken.
- **Drain and restoration.**
  - An ability score close to the point where it kills counts as badly hurt.
  - Restoration-type spells are valued by what they heal on the stat the game picks.
  - Death Ward is valued against energy drain.
- **Shifter forms** that grant Pounce are credited for it.
- **Archers** behind cover take a short sideways step to see their target.
- **Settings.**
  - The heal threshold and the friendly-fire switch are now set per character, with clearer descriptions.
  - Settings are saved safely, and old settings files still load.
- **The old real-time engine is removed.** Real time uses the same tactical engine as turn-based.
- **Faster:** large fights decide faster, and decisions allocate less memory.

## Fixes

- Toggles (Inspired Rage, songs, stances, Griffon Aspect, infusions) start again. A v0.5.0 test build had refused them.
- A character whose attack walk is just longer than one move now advances instead of standing idle for the turn.
- Mounted walks in real time are checked for harmful areas along the mount's own path.
- Other mods' toggle locks (CodexLib) are respected, and an update to a mod the AI reads is reported once.
- Many smaller corrections from the v0.5.0 audit (19 findings); see `docs/AUDIT_V050_REMEDIATION.md`.

## Install

Install or update the ZIP through Unity Mod Manager. UMM should show **0.5.50**. Existing settings remain under
`CompanionAI_Pathfinder`.
