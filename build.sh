#!/bin/sh
# Builds HCTCustomRace.dll. REFS = folder with the game's Managed DLLs + BepInEx.dll + 0Harmony.dll
REFS=${REFS:-../refs}
CSC=${CSC:-/usr/lib/dotnet/sdk/8.0.134/Roslyn/bincore/csc.dll}
set --
for r in mscorlib System System.Core UnityEngine UnityEngine.CoreModule UnityEngine.IMGUIModule UnityEngine.UI UnityEngine.UIModule \
         UnityEngine.AnimationModule UnityEngine.TextRenderingModule Unity.TextMeshPro InControl Assembly-CSharp \
         aq-ui-framework aq-framework Unity.Ayrton UnityEngine.AudioModule BepInEx 0Harmony; do
  set -- "$@" "-r:$REFS/$r.dll"
done
mkdir -p out
dotnet "$CSC" -nologo -noconfig -nostdlib+ -target:library -langversion:7.3 -optimize+ -deterministic \
  -out:out/HCTCustomRace.dll "$@" src/*.cs
