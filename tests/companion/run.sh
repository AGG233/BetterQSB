#!/usr/bin/env bash
# Run from the repository root after a Release build.
set -eu
src=tests/companion
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
sdk=$(dotnet --version)
compiler="$(dotnet --list-sdks | awk -v sdk="$sdk" '$1==sdk {print $2}' | tr -d '[]')/$sdk/Roslyn/bincore/csc.dll"
compile_case() {
  local name=$1
  shift
  dotnet "$compiler" /nologo /nostdlib /r:/usr/lib/mono/4.5/{mscorlib,System,System.Core,System.Numerics}.dll /out:"$out/$name.exe" "$@"
  mono "$out/$name.exe"
}
export MONO_PATH="/usr/lib/mono/4.5:$PWD/QSB/bin/Release:$PWD/SteamTransportTest/standaloneLibs:$PWD/MirrorWeaver/bin/Release"
compile_case codec /r:QSB/bin/Release/Concentus.dll QSB/HelmetRadio/VoiceCodec.cs "$src/Codec.cs"
compile_case lifecycle /r:QSB/bin/Release/QSB.dll /r:MirrorWeaver/bin/Release/{Assembly-CSharp,Mono.Cecil,Newtonsoft.Json,UnityEngine.CoreModule}.dll /r:/usr/lib/mono/4.5/Facades/{System.Runtime,netstandard}.dll "$src/LifecycleTest.cs"
compile_case packets /r:MirrorWeaver/bin/Release/Assembly-CSharp.dll /r:/usr/lib/mono/4.5/Facades/{System.Runtime,netstandard}.dll /r:QSB/bin/Release/{QSB,Mirror}.dll /r:MirrorWeaver/bin/Release/UnityEngine.CoreModule.dll "$src/Packets.cs"
python3 "$src/state/check.py" "$out"
compile_case state "$out/check.cs" QSB/Player/PlayerInfoParts/DreamWorld.cs QSB/EchoesOfTheEye/Ghosts/{GhostPlayer,QSBGhostSensorData}.cs
compile_case camera "$src"/camera/*.cs QSB/Spectate/{SpectateManager,SpectateDreamSunOverridePatch}.cs
compile_case artifacts QSB/EchoesOfTheEye/DreamLantern/ArtifactPool/ArtifactGroup.cs "$src/ArtifactGroupTest.cs"
compile_case recital QSB/EyeOfTheUniverse/MultiplayerFinale/Recital.cs "$src/RecitalTest.cs"
compile_case radio QSB/HelmetRadio/RadioRoute.cs "$src/RadioTest.cs"
compile_case storage /r:/usr/lib/mono/4.5/System.Web.Extensions.dll QSB/HelmetRadio/RadioHabituation.cs QSB/TravelJournal/{TravelJournalStore,TravelJournalData,JournalPublication}.cs "$src/StorageTest.cs"
compile_case chord QSB/Inputs/CompanionCode.cs "$src/ChordTest.cs"
compile_case shortcuts QSB/Inputs/CompanionShortcutGate.cs "$src/ShortcutTest.cs"
compile_case keys /r:MirrorWeaver/bin/Release/Unity.InputSystem.dll /r:/usr/lib/mono/4.5/Facades/{System.Runtime,netstandard}.dll QSB/Inputs/CompanionKeys.cs "$src/KeysTest.cs"
compile_case voice /r:QSB/bin/Release/Concentus.dll QSB/HelmetRadio/{VoicePlayback,VoiceCodec,VoiceResampler}.cs "$src/VoicePlaybackTest.cs"
compile_case voice_audio /r:QSB/bin/Release/Concentus.dll QSB/HelmetRadio/{VoiceDenoiser,VoiceDereverbWpe,VoiceReferenceTap,VoiceInputProcessor,VoicePlayback,VoiceCodec,VoiceResampler}.cs "$src/VoiceAudioTest.cs"
compile_case ownership QSB/OrbSync/WorldObjects/DragLedger.cs QSB/OwnershipSync/OwnershipRequestGate.cs "$src/OwnershipGateTest.cs"
