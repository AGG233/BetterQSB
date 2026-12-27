using QSB.Companion;
using QSB.HelmetRadio;
using QSB.Inputs;
using QSB.Player;
using QSB.ServerSettings;
using QSB.TravelJournal;
using QSB.TriggerSync.WorldObjects;
using QSB.UI;
using QSB.Utility;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace QSB.HUD;

// This canvas belongs to the current scene, never to a helmet or camera.
public sealed class FinaleHud : MonoBehaviour, IAddComponentOnStart
{
	private sealed class Row
	{
		internal RectTransform Root;
		internal CanvasGroup Group;
		internal Text Name;
		internal string PlayerName;
		internal Image Eye;
		internal VoiceLevelIndicator Levels;
		internal VoiceStatusIcon Voice;
		internal uint PlayerId;
		internal bool Speaking => Levels?.Speaking ?? Voice.Speaking;
	}

	private GameObject _canvas;
	private bool _eyeLayout;
	private CanvasGroup _group;
	private readonly List<Row> _rows = new();
	private Transform _eyeList;
	private PlayerBox _boxPrefab;
	private Sprite _eye;
	private float _lastVoice;
	private Text _notice;
	private static float _noticeUntil;
	private static bool _hidden;
	internal static bool Suppressed => _hidden || QSBInflationTrigger.Current?.Cinematic == true ||
		QSBInflationTrigger.Current?.Transition == true || QSBSceneManager.CurrentScene == OWScene.PostCreditsScene && !TravelJournalManager.ShowingMemorial;

	internal static void RemindMuted() => _noticeUntil = Time.unscaledTime + 2;
	internal static void ResetSession()
	{
		_hidden = false;
		_noticeUntil = 0;
	}

	private static void Place(RectTransform rect, float x, float y, float w, float h)
	{
		rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1, 1);
		rect.anchoredPosition = new Vector2(x, y);
		rect.sizeDelta = new Vector2(w, h);
	}

	private bool EnsureEyeList()
	{
		if (_eyeList != null) return true;
		var bundle = QSBCore.HUDAssetBundle;
		if (bundle == null) return false;
		var groupPrefab = bundle.LoadAsset<GameObject>("assets/Prefabs/multiplayergroup.prefab");
		var listPrefab = groupPrefab?.transform.Find("PlayerList");
		_boxPrefab = bundle.LoadAsset<GameObject>("assets/Prefabs/playerbox.prefab")?.GetComponent<PlayerBox>();
		if (listPrefab == null || _boxPrefab == null || _boxPrefab.PlayerName == null || _boxPrefab.InfoImage == null)
			return false;

		// Keep the original spacing and anchors without duplicating the chat controls.
		var group = OWUIFactory.CreateRect("EyeRoster", _canvas.transform);
		MultiplayerHUDManager.PositionGroup(group);
		_eyeList = Instantiate(listPrefab, group, false);
		_eye = EyeSymbol.Get();
		return true;
	}

	private Row AddEyeRow()
	{
		// AssignPlayer would replace the real HUDBox and request network resync.
		var box = Instantiate(_boxPrefab, _eyeList, false);
		box.enabled = false;
		box.InfoImage.sprite = _eye;
		var row = new Row
		{
			Root = (RectTransform)box.transform,
			Group = box.gameObject.AddComponent<CanvasGroup>(),
			Name = box.PlayerName,
			Eye = box.InfoImage,
			Levels = new VoiceLevelIndicator(box.transform)
		};
		_rows.Add(row);
		return row;
	}

	private Row AddCreditsRow()
	{
		var root = OWUIFactory.CreateRect("Traveler", _canvas.transform);
		var row = new Row
		{
			Root = root, Group = root.gameObject.AddComponent<CanvasGroup>(),
			Name = OWUIFactory.CreateText(root, "VoiceName", "", 20, OWUITheme.SoftWhite)
		};
		row.Name.horizontalOverflow = HorizontalWrapMode.Wrap;
		row.Name.verticalOverflow = VerticalWrapMode.Truncate;
		row.Name.resizeTextForBestFit = true;
		row.Name.resizeTextMinSize = 12;
		row.Name.resizeTextMaxSize = 20;
		row.Voice = new VoiceStatusIcon(row.Name);
		Place(row.Name.rectTransform, 0, 0, 168, 32);
		Place(row.Root, -62, -64 - _rows.Count * 36, 204, 32);
		_rows.Add(row);
		return row;
	}

	private void LateUpdate()
	{
		var scene = QSBSceneManager.CurrentScene;
		var eye = scene == OWScene.EyeOfTheUniverse;
		var credits = RadioEnvironment.IsCreditsScene(scene);
		var now = Time.unscaledTime;
		if (!QSBCore.IsInMultiplayer || (!eye && !credits)) _hidden = false;
		else if (Application.isFocused && !OWTime.IsPaused() && !CompanionSession.Modal &&
			!OWInput.IsInputMode(InputMode.KeyboardInput | InputMode.Rebinding | InputMode.Dialogue) &&
			Keyboard.current?[CompanionKeys.Get(Key.F10)].wasPressedThisFrame == true)
			_hidden = !_hidden;

		var notice = now < _noticeUntil;
		var list = (eye || credits) && ServerSettingsManager.ShowExtraHUD;
		if (!QSBCore.IsInMultiplayer || (!list && !notice) || Suppressed ||
			(eye && (CompanionSession.LocalId == 0 || !QSBPlayerManager.PlayerExists(CompanionSession.LocalId)
				|| QSBPlayerManager.LocalPlayer.OnSolanumsWildRide)))
		{
			if (_canvas != null) _canvas.SetActive(false);
			return;
		}

		// The scene id can change before Unity destroys the previous scene's canvas.
		if (_canvas != null && _eyeLayout != eye)
		{
			_canvas.SetActive(false);
			Destroy(_canvas);
			_canvas = null;
		}
		if (_canvas == null)
		{
			_eyeLayout = eye;
			_rows.Clear();
			_canvas = OWUIFactory.CreateCanvas("QSB_VoiceRoster", 115, false, out _group);
			_group.alpha = 0;
			_lastVoice = now - 2;
			_notice = OWUIFactory.CreateText(_canvas.transform, "MuteReminder", "", 20, OWUITheme.PrimaryAmber, TextAnchor.MiddleRight);
			Place(_notice.rectTransform, -48, -12, 290, 30);
			_eyeList = null;
		}
		_canvas.SetActive(true);
		_notice.gameObject.SetActive(notice);
		if (notice) _notice.text = CompanionSession.Chinese ? "麦克风已关闭" : "Microphone muted";
		var count = 0;
		var finale = QSBInflationTrigger.Current;
		if (list && (!eye || EnsureEyeList()))
		{
			var readyColor = Color.Lerp(OWUITheme.WarmGold, OWUITheme.SoftWhite,
				Mathf.SmoothStep(0, 1, finale?.CountdownProgress ?? 0f));
			foreach (var player in QSBPlayerManager.PlayerList)
			{
				var row = count < _rows.Count ? _rows[count] : eye ? AddEyeRow() : AddCreditsRow();
				row.Root.gameObject.SetActive(true);
				if (row.PlayerId != player.PlayerId)
				{
					row.Voice?.Hide();
					row.Levels?.Hide();
					row.PlayerId = player.PlayerId;
				}
				var name = player.Name ?? "";
				if (row.PlayerName != name)
				{
					row.PlayerName = name;
					row.Name.text = eye ? name.ToUpper() : name;
				}
				if (eye)
				{
					row.Levels.Tick(player.PlayerId);
					row.Eye.color = finale?.IsReadyToDepart(player.PlayerId) == true ? readyColor : EyeSymbol.NormalColor;
				}
				else
				{
					row.Voice.Tick(player.PlayerId);
					if (row.Speaking) _lastVoice = now;
				}
				count++;
			}
		}
		for (int i = count; i < _rows.Count; i++) _rows[i].Root.gameObject.SetActive(false);
		var dt = 1 - Mathf.Exp(-10 * Time.unscaledDeltaTime);
		var subdued = eye && PlayerState.InConversation();
		_group.alpha = Mathf.Lerp(_group.alpha, 1, dt);
		if (eye && finale != null) _group.alpha = Mathf.Min(_group.alpha, finale.RosterOpacity);
		for (int i = 0; i < count; i++)
		{
			var row = _rows[i];
			var speaking = row.Speaking;
			var local = row.PlayerId == CompanionSession.LocalId;
			var alpha = speaking ? 1f : eye ? (subdued ? .62f : 1f) : local ? .55f :
				now - _lastVoice < .4f ? .5f : now - _lastVoice < 8f ? .35f : .2f;
			row.Group.alpha = Mathf.Lerp(row.Group.alpha, alpha, dt);
			if (!eye) row.Name.color = speaking || local ? OWUITheme.SoftWhite : OWUITheme.MutedText;
		}
	}
}
