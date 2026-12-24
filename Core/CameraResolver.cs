using EFT.CameraControl;
using UnityEngine;

namespace CombatAugmentationSystem.Client.Core;

/// <summary>
/// 统一相机解析（SPT 5.0）：
///  · 主相机：优先 CameraManager.Instance.Camera，其次 "FPS Camera"，最后 Camera.main；
///  · 瞄具相机（PiP 倍镜）：通过 CameraManager.Instance.OpticCameraManager.Camera 解析。
/// </summary>
internal static class CameraResolver
{
    private static Camera? _cached;

    internal static Camera? Resolve()
    {
        try
        {
            if (CameraManager.Exist)
            {
                var mgrCam = CameraManager.Instance?.Camera;
                if (mgrCam != null)
                {
                    _cached = mgrCam;
                    return _cached;
                }
            }
        }
        catch
        {
        }

        if (_cached != null)
            return _cached;

        try
        {
            var go = GameObject.Find("FPS Camera");
            if (go != null)
                _cached = go.GetComponent<Camera>();
        }
        catch
        {
        }

        if (_cached == null)
            _cached = Camera.main;

        return _cached;
    }

    internal static Camera? ResolveOptic()
    {
        try
        {
            if (!CameraManager.Exist)
                return null;

            var opticMgr = CameraManager.Instance?.OpticCameraManager;
            if (opticMgr == null)
                return null;

            var opticCam = opticMgr.Camera;
            if (opticCam != null && opticCam.enabled && opticCam.gameObject.activeInHierarchy)
                return opticCam;
        }
        catch
        {
        }

        return null;
    }

    internal static void Reset() => _cached = null;
}
