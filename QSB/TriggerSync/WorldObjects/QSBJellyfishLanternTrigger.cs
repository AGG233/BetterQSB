using Cysharp.Threading.Tasks;
using QSB.Messaging;
using QSB.Player;
using QSB.TriggerSync.Messages;
using System.Threading;

namespace QSB.TriggerSync.WorldObjects;

public class QSBJellyfishLanternTrigger : QSBTrigger<JellyfishLanternController>
{
	private bool _triggered;

	public override async UniTask Init(CancellationToken ct)
	{
		await base.Init(ct);
		AttachedObject.OnEntry -= TriggerOwner.OnEntry;
	}

	public override void SendInitialState(uint to)
	{
		if (_triggered)
		{
			((IQSBTrigger)this).SendMessage(new TriggerMessage(true) { To = to });
		}
	}

	protected override void OnEnter(PlayerInfo player)
	{
		if (_triggered)
		{
			return;
		}

		_triggered = true;
		var playerDetector = Locator.GetPlayerDetector();
		if (TriggerOwner != null && playerDetector != null)
		{
			TriggerOwner.OnEntry(playerDetector);
		}
	}
}
