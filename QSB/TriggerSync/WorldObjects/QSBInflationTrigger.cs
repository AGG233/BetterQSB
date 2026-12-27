using Cysharp.Threading.Tasks;
using QSB.Player;
using QSB.WorldSync;
using System.Threading;
using UnityEngine;

namespace QSB.TriggerSync.WorldObjects;

public partial class QSBInflationTrigger : QSBTrigger<CosmicInflationController>
{
	internal static QSBInflationTrigger Current { get; private set; }
	internal bool FinaleStarted => _phase != Phase.Idle;
	internal int WaitingFor { get; private set; }
	internal static bool Chinese => TextTranslation.Get()?.GetLanguage() == TextTranslation.Language.CHINESE_SIMPLE;

	public override UniTask Init(CancellationToken ct)
	{
		// Entry alone must never cast a vote. Leave the game's formation intact.
		AttachedObject.OnEntry -= TriggerOwner.OnEnterFogSphere;
		Current = this;
		PrepareAudio();
		return UniTask.CompletedTask;
	}

	public override void OnRemoval()
	{
		if (Current == this) Current = null;
		ResetAdmissions();
		if (AttachedObject != null && TriggerOwner != null)
			AttachedObject.OnEntry += TriggerOwner.OnEnterFogSphere;
		if (_companionRenderer != null)
		{
			_companionRenderer.End();
			_companionRenderer = null;
		}
		UnregisterConfirmPrompts();
		ReleasePerformance();
	}

	internal void Tick()
	{
		if (!QSBWorldSync.AllObjectsReady || TriggerOwner == null || Cinematic) return;
		if (TriggerOwner._state is CosmicInflationController.State.Forming or CosmicInflationController.State.ReadyToCollapse)
			UpdatePerformance();
	}

	private void StartCollapse()
	{
		if (_phase == Phase.Collapse) return;
		Change(Phase.Collapse);
		WaitingFor = 0;
		_confirmNearSphere = false;
		UnregisterConfirmPrompts();
		HidePerformanceUI();
		StopMusic();
		if (_voice != null) _voice.Stop();
		foreach (var source in _notes.Values)
			if (source != null) source.Stop();
		_props.Reset();
		AttachedObject?.SetTriggerActivation(false);
		TriggerOwner._probeDestroyTrigger?.SetTriggerActivation(false);
		TriggerOwner._inflateOnButtonPress = false;
		TriggerOwner.StartCollapse();
		foreach (var p in QSBPlayerManager.PlayerList)
			if (!p.IsLocalPlayer) p.SetVisible(true, .25f);
		_companionRenderer = TriggerOwner.gameObject.AddComponent<FinaleCompanionRenderer>();
		_companionRenderer.Begin(this);
	}
}
