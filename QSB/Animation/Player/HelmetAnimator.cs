using OWML.Common;
using QSB.PlayerBodySetup.Remote;
using QSB.Utility;
using UnityEngine;

namespace QSB.Animation.Player;

[UsedInUnityProject]
public class HelmetAnimator : MonoBehaviour
{
    public Transform FakeHelmet;
    public Transform FakeHead;
    public GameObject SuitGroup;

    private QSBDitheringAnimator _fakeHelmetDitheringAnimator;

    private const float ANIM_TIME = 0.5f;
    private bool _isPuttingOnHelmet;
    private bool _isTakingOffHelmet;
    private bool _hasExplicitState;

    private bool EnsureInitialized()
    {
        if (_fakeHelmetDitheringAnimator == null && FakeHelmet != null)
        {
            _fakeHelmetDitheringAnimator = FakeHelmet.GetComponent<QSBDitheringAnimator>();
        }

        return _fakeHelmetDitheringAnimator != null && FakeHelmet != null && FakeHead != null && SuitGroup != null;
    }

    private void Awake()
    {
        EnsureInitialized();
    }

    public void Start()
    {
        EnsureInitialized();

        if (!_hasExplicitState && FakeHead != null)
        {
            FakeHead.gameObject.SetActive(false);
        }
    }

    public void RemoveHelmet()
    {
        if (!EnsureInitialized())
        {
            return;
        }

        if (!SuitGroup.activeSelf)
        {
            DebugLog.DebugWrite($"Trying to remove helmet when player is not wearing suit!", MessageType.Error);
            return;
        }

        _hasExplicitState = true;
        _isPuttingOnHelmet = false;
        _fakeHelmetDitheringAnimator.SetVisible(true);
        FakeHelmet.gameObject.SetActive(true);
        FakeHead.gameObject.SetActive(true);
        _fakeHelmetDitheringAnimator.SetVisible(false, ANIM_TIME);
        _isTakingOffHelmet = true;
    }

    public void PutOnHelmet()
    {
        if (!EnsureInitialized())
        {
            return;
        }

        if (!SuitGroup.activeSelf)
        {
            DebugLog.DebugWrite($"Trying to put on helmet when player is not wearing suit!", MessageType.Error);
            return;
        }

        _hasExplicitState = true;
        _isTakingOffHelmet = false;
        _fakeHelmetDitheringAnimator.SetVisible(false);
        FakeHead.gameObject.SetActive(true);
        FakeHelmet.gameObject.SetActive(true);
        _fakeHelmetDitheringAnimator.SetVisible(true, ANIM_TIME);
        _isPuttingOnHelmet = true;
    }

    public void SetHelmetInstant(bool helmetOn)
    {
        if (!EnsureInitialized())
        {
            return;
        }

        _hasExplicitState = true;
        _isPuttingOnHelmet = false;
        _isTakingOffHelmet = false;

        if (helmetOn && SuitGroup.activeSelf)
        {
            FakeHelmet.gameObject.SetActive(true);
            _fakeHelmetDitheringAnimator.SetVisible(true);
            FakeHead.gameObject.SetActive(false);
        }
        else
        {
            _fakeHelmetDitheringAnimator.SetVisible(false);
            FakeHelmet.gameObject.SetActive(false);
            // If the player is currently wearing their suit but has no helmet on, make sure to make the head visible (#655)
            FakeHead.gameObject.SetActive(SuitGroup.activeSelf);
        }
    }

    public void OnSuitStateChanged(bool suitedUp)
    {
        if (!EnsureInitialized())
        {
            return;
        }

        if (!suitedUp)
        {
            _isPuttingOnHelmet = false;
            _isTakingOffHelmet = false;
            _fakeHelmetDitheringAnimator.SetVisible(false);
            FakeHelmet.gameObject.SetActive(false);
            FakeHead.gameObject.SetActive(false);
            return;
        }

        if (!FakeHelmet.gameObject.activeSelf && !_isPuttingOnHelmet)
        {
            FakeHead.gameObject.SetActive(true);
        }
    }

    private void Update()
    {
        if (!EnsureInitialized())
        {
            return;
        }

        if (_isPuttingOnHelmet && _fakeHelmetDitheringAnimator.FullyVisible)
        {
            _isPuttingOnHelmet = false;
            FakeHead.gameObject.SetActive(false);
        }

        if (_isTakingOffHelmet && _fakeHelmetDitheringAnimator.FullyInvisible)
        {
            _isTakingOffHelmet = false;
            FakeHelmet.gameObject.SetActive(false);

            if (!SuitGroup.activeSelf)
            {
                FakeHead.gameObject.SetActive(false);
            }
        }
    }
}
