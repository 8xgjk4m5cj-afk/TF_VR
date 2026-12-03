@echo off
rem TF_VR dedicated server launcher. Edit this line to change the map, player slots or bots.
rem Other examples:  +hostname "My Server"  +sv_password secret  +rcon_password adminpw  -port 27016
title TF_VR Server
cd /d "%~dp0"
if exist TFVR_Server.exe (
  TFVR_Server.exe -port 27015 -maxplayers 24 +map koth_ridgeline +tfvr_bot_quota 0
) else (
  dotnet TFVR_Server.dll -port 27015 -maxplayers 24 +map koth_ridgeline +tfvr_bot_quota 0
)
pause
