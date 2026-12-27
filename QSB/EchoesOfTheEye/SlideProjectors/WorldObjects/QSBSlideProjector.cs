using Cysharp.Threading.Tasks;
using QSB.EchoesOfTheEye.SlideProjectors.Messages;
using QSB.Messaging;
using QSB.Player;
using QSB.WorldSync;
using System.Threading;

namespace QSB.EchoesOfTheEye.SlideProjectors.WorldObjects;

public class QSBSlideProjector : WorldObject<SlideProjector>
{
	private uint _user;

	public override async UniTask Init(CancellationToken ct) =>
		QSBPlayerManager.OnRemovePlayer += OnPlayerLeave;

	public override void OnRemoval() =>
		QSBPlayerManager.OnRemovePlayer -= OnPlayerLeave;

	private void OnPlayerLeave(PlayerInfo player)
	{
		if (!QSBCore.IsHost)
		{
			return;
		}
		if (_user == player.PlayerId)
		{
			this.SendMessage(new UseSlideProjectorMessage(false));
		}
	}

	public override void SendInitialState(uint to)
	{
		this.SendMessage(new UseSlideProjectorMessage(_user) { To = to });
		if (AttachedObject._slideItem != null && AttachedObject._slideItem.slidesContainer.slideIndex != 0)
		{
			this.SendMessage(new SetSlideIndexMessage(AttachedObject._slideItem.slidesContainer.slideIndex, true, false) { To = to });
		}
	}

	public void SetSlideIndex(int index, bool forward, bool playEffects)
	{
		if (AttachedObject._slideItem == null)
		{
			return;
		}

		var container = AttachedObject._slideItem.slidesContainer;
		if (index < 0 || index >= container.slideCount)
		{
			return;
		}

		if (container.slideIndex == index)
		{
			return;
		}

		container.slideIndex = index;

		if (container.slideIndex != index || !playEffects)
		{
			return;
		}

		if (AttachedObject._oneShotSource != null)
		{
			AttachedObject._oneShotSource.PlayOneShot(forward ? AudioType.Projector_Next : AudioType.Projector_Prev);
		}

		if (AttachedObject.IsProjectorFullyLit())
		{
			container.SetCurrentRead();
			container.TryPlayMusicForCurrentSlideTransition(forward);
		}

		if (AttachedObject._gearInterface != null)
		{
			AttachedObject._gearInterface.AddRotation(forward ? 45f : -45f, 0f);
		}
	}

	/// <summary>
	/// called both locally and remotely
	/// </summary>
	public void SetUser(uint user)
	{
		AttachedObject._interactReceiver.SetInteractionEnabled(user == 0 || user == _user);
		_user = user;

		if (user != 0)
		{
			if (AttachedObject._slideItem != null && AttachedObject.IsProjectorFullyLit())
			{
				AttachedObject._slideItem.slidesContainer.TryPlayMusicForCurrentSlideInclusive();
			}
		}
		else
		{
			Locator.GetSlideReelMusicManager().OnExitSlideProjector();
		}
	}
}
