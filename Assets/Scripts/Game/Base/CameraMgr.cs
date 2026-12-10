using System.Linq;
using UnityEngine;
using UnityEngine.Rendering.Universal;

public class CameraMgr : ManagerBase
{
    private Camera _uiCamera;
    public Camera MainCamera { get; private set; }

    public void BindUICamera(Camera uiCamera)
    {
        _uiCamera = uiCamera;
    }

    public void SetMainCamera(string cameraName)
    {
        if (!_uiCamera)
        {
            Log.Error("UI 相机尚未初始化");
            return;
        }

        var camera = Camera.allCameras.FirstOrDefault(cam => string.Equals(cam.name, cameraName));
        if (!camera)
        {
            Log.Error("想要设置的相机不存在：", cameraName);
            return;
        }

        var cameraData = camera.GetUniversalAdditionalCameraData();
        cameraData.renderType = CameraRenderType.Base;
        var cameraStack = cameraData.cameraStack;
        if (cameraStack == null)
        {
            Log.Error("场景相机不支持叠加 UI 相机：", camera.name);
            return;
        }

        _uiCamera.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Overlay;
        if (!cameraStack.Contains(_uiCamera))
            cameraStack.Add(_uiCamera);
        MainCamera = camera;
    }

    public override void OnSceneExit(string sceneNm)
    {
        // 旧场景的相机堆栈保留到场景卸载，以便继续显示加载界面。
        MainCamera = null;
    }
}
