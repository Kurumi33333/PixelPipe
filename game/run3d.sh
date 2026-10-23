#!/bin/bash
# 3D-scenery comparison variant: rebuild Echo3D scene, build the player into Build3D, take screenshots into game/shots3d
U="D:/App/Unity/Editor/Unity.exe"; P=EchoDemo; G=D:/Code_project/PixelPipe/game
rm -rf $G/Build3D
"$U" -batchmode -nographics -quit -projectPath $P -executeMethod EchoDemo.Editor.EchoBuilder.BuildAll3D -logFile build3d.log
grep -n "error CS\|Exception\|\[Echo3D\]" build3d.log | head -20
"$U" -batchmode -nographics -quit -projectPath $P -executeMethod EchoDemo.Editor.EchoBuilder.BuildPlayer -town3d -out $G/Build3D/Echo.exe -logFile player3d.log
grep -n "player build\|error CS\|Exception" player3d.log | head
rm -rf shots3d; "$G/Build3D/Echo.exe" -screen-width 1920 -screen-height 1080 -screen-fullscreen 0 -shots $G/shots3d -logFile $G/play3d.log
ls shots3d
