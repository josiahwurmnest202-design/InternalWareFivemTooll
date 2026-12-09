# InternalWare Fivem Tool
Sound Editor (RESIDENT.rpf / WEAPONS_PLAYER.rpf) + Graphics Editor (sky, clouds, rain, fog, lighting, color).

## Build with GitHub (no PC setup)
1. Create a new GitHub repo and upload everything in this folder (keep the .github folder).
2. Go to the Actions tab, run "Build InternalWare Fivem Tool" (it also runs on every push).
3. Open the finished run and download the "InternalWareFivemTool" artifact. Unzip and run InternalWareFivemTool.exe.

If the build fails, open the failed step and paste the error text to Claude.

## Status
First draft, not compiled or tested. CodeWalker calls (GTA5Keys.LoadFromPath arguments, AWC stream read/write in
AwcBuilder.cs) may need adjusting to the CodeWalker version the workflow clones.
