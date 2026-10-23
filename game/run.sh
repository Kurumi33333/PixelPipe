#!/bin/bash
# rebuild scene, build the Windows player, run it headlessly to take screenshots into game/shots
U="D:/App/Unity/Editor/Unity.exe"; P=EchoDemo; G=D:/Code_project/PixelPipe/game
rm -rf $G/Build
"$U" -batchmode -nographics -quit -projectPath $P -executeMethod EchoDemo.Editor.EchoBuilder.BuildAll -logFile build.log
grep -n "error CS\|Exception" build.log | head
"$U" -batchmode -nographics -quit -projectPath $P -executeMethod EchoDemo.Editor.EchoBuilder.BuildPlayer -out $G/Build/Echo.exe -logFile player.log
grep -n "player build\|error CS\|Exception" player.log | head
rm -rf shots; "$G/Build/Echo.exe" -screen-width 1920 -screen-height 1080 -screen-fullscreen 0 -shots $G/shots -logFile $G/play.log
ls shots
