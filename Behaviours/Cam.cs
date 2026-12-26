//#define FPSCOUNT

using Camera2.Configuration;
using Camera2.HarmonyPatches;
using Camera2.Interfaces;
using Camera2.Middlewares;
using Camera2.UI;
using Camera2.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Camera2.Behaviours {

#if DEBUG
	public
#endif
	class Cam2 : MonoBehaviour {
		internal new string name { get; private set; } = null;
		internal string configPath { get => ConfigUtil.GetCameraPath(name); }

		internal bool isCurrentlySelectedInSettings => SettingsView.cam == this && Coordinator.instance && Coordinator.instance.settingsView && Coordinator.instance.settingsView.isActiveAndEnabled;

		internal Camera UCamera { get; private set; } = null;
		internal CameraSettings settings { get; private set; } = null;
		internal RenderTexture renderTexture { get; private set; } = null;
		/// <summary>
		/// The finished image, which is what gets shown. The camera itself renders to renderTexture
		/// </summary>
		internal RenderTexture displayTexture { get; private set; } = null;

		internal CameraDesktopView previewImage { get; private set; } = null;
		internal PositionableCam worldCam { get; private set; } = null;

		internal IMHandler[] middlewares { get; private set; }

		internal Transformer transformer;
		internal TransformChain transformchain;

		public void Awake() {
			DontDestroyOnLoad(gameObject);
		}

		ParentShield shield;
		public void SetOrigin(Transform parent, bool startFromParentTransform = true, bool unparentOnDisable = true) {
			if(transform.parent == parent)
				return;

			if(parent == null) {
				transform.parent = null;

				DontDestroyOnLoad(gameObject);
			} else {
				if(shield == null)
					shield = new GameObject($"Cam2_{name}_Parenter").AddComponent<ParentShield>();

				shield.Init(this, parent, !startFromParentTransform);

				transform.SetParent(shield.transform, !startFromParentTransform);
			}

			settings.ApplyPositionAndRotation();
		}


		internal void UpdateRenderTextureAndView() {
			// Screen can be 0 while the window is minimized, and textures have an upper limit
			var w = Mathf.Clamp((int)Math.Round(settings.viewRect.width * Screen.width * settings.renderScale), 1, SystemInfo.maxTextureSize);
			var h = Mathf.Clamp((int)Math.Round(settings.viewRect.height * Screen.height * settings.renderScale), 1, SystemInfo.maxTextureSize);
			// Unity only takes 1 / 2 / 4 / 8, a config could have anything in between
			var antiAliasing = settings.antiAliasing >= 8 ? 8 : settings.antiAliasing >= 4 ? 4 : settings.antiAliasing >= 2 ? 2 : 1;

			var sizeChanged = renderTexture == null || renderTexture.width != w || renderTexture.height != h || renderTexture.antiAliasing != antiAliasing;
			var oldTexture = sizeChanged ? renderTexture : null;
			var oldDisplayTexture = sizeChanged ? displayTexture : null;

			if(sizeChanged) {
				renderTexture = new RenderTexture(w, h, 24) { //, RenderTextureFormat.ARGB32
					name = $"Cam2_{name}",
					useMipMap = false,
					antiAliasing = antiAliasing,
					anisoLevel = 1,
					useDynamicScale = false
				};

				// Nothing is rendered to this one, only copied, so it needs neither depth nor AA
				var displayDesc = renderTexture.descriptor;
				displayDesc.msaaSamples = 1;
				displayDesc.depthBufferBits = 0;
				displayTexture = new RenderTexture(displayDesc) { name = $"Cam2_{name}_Display", anisoLevel = 1 };

				UCamera.aspect = (float)w / (float)h;
				UCamera.targetTexture = renderTexture;
				if(worldCam != null)
					worldCam.SetSource(this);

				RequestRender();
			}

			if(previewImage != null && (sizeChanged || previewImage.rekt.anchorMin != settings.viewRect.MinAnchor() || previewImage.rekt.anchorMax != settings.viewRect.MaxAnchor()))
				previewImage.SetSource(this);

			// Only once nothing uses it anymore, Unity complains when releasing the target of a camera
			if(oldTexture != null) {
				oldTexture.Release();
				Destroy(oldTexture);
			}

			if(oldDisplayTexture != null) {
				oldDisplayTexture.Release();
				Destroy(oldDisplayTexture);
			}
		}

		internal void ShowWorldCamIfNecessary() {
			if(worldCam == null)
				return;

			bool doShowCam =
				settings.type == Configuration.CameraType.Positionable &&
				settings.worldCamVisibility != WorldCamVisibility.Hidden &&
				(settings.worldCamVisibility != WorldCamVisibility.HiddenWhilePlaying || !SceneUtil.isSongPlaying);

			worldCam.gameObject.SetActive(doShowCam || (UI.SettingsView.cam == this && settings.type == Configuration.CameraType.Positionable));
		}

		internal void UpdateDepthTextureActive() {
			if(UCamera == null)
				return;

			var useDepth = HookSettingsManager.useDepthTexture || settings?.PostProcessing.forceDepthTexture == true;

			UCamera.depthTextureMode = useDepth ? DepthTextureMode.Depth : DepthTextureMode.None;
			// URP ignores depthTextureMode, it only renders a depth texture when asked to through its camera data
			UCamera.GetUniversalAdditionalCameraData().requiresDepthTexture = useDepth;
		}

		static readonly HashSet<string> CameraBehavioursToDestroy = new HashSet<string>() { 
			"AudioListener", "LIV", "MainCamera", "MeshCollider", "TrackedPoseDriver", "DepthTextureController",
			// Changes the culling mask in its Start(), which would overrule what the camera is configured to show
			"MainCameraCullingMask",
			// SiraUtil's FPFC controller (added to the main camera when launched with fpfc). It requires TrackedPoseDriver,
			// so it has to go too, and before it, or Unity refuses to remove the TrackedPoseDriver.
			"CameraController"
		};

		public void Init(string name, CameraDesktopView presentor = null, bool loadConfig = false, bool rename = false) {
			if(this.name != null) {
				if(rename) {
					this.name = name;
					if(loadConfig) settings.Load(true);
				}
				return;
			}

			this.name = name;
			previewImage = presentor;

			// Cloning into an inactive parent so the components we strip below never get to Awake (MainCamera would initialize LIV)
			var cloneHolder = new GameObject("Cam2_CloneHolder");
			cloneHolder.SetActive(false);
			// Destroy is deferred, so this can already happen here. Otherwise it would be left behind if something below fails
			Destroy(cloneHolder);

			var camClone = Instantiate(SceneUtil.GetMainCameraButReally(), Vector3.zero, Quaternion.identity, cloneHolder.transform);
			camClone.name = "Cam";

			UCamera = camClone.GetComponent<Camera>();
			UCamera.farClipPlane = 5000f;
			UCamera.enabled = false;
			UCamera.tag = "Untagged";
			UCamera.clearFlags = CameraClearFlags.SolidColor;
			// As long as Unity considers this a VR camera it would use the size and FOV of the HMD
			UCamera.stereoTargetEye = StereoTargetEyeMask.None;
			// The factor for this comes from the HMD (Render Viewport Scale), our own textures are not scaled with it
			UCamera.allowDynamicResolution = false;

			// Same setup the game uses for its own desktop (Smooth) camera: A standalone, non-XR URP camera
			var cameraData = UCamera.GetUniversalAdditionalCameraData();
			cameraData.renderType = CameraRenderType.Base;
			cameraData.allowXRRendering = false;
			cameraData.cameraStack?.Clear();

			DesktopRenderScale.Register(UCamera);
			UpdateDepthTextureActive();

			transformchain = new TransformChain(transform, UCamera.transform);
			transformer = transformchain.AddOrGet("Position", TransformerOrders.PositionOffset, false);


			// Has to be immediate, else they'd still wake up once the clone is moved out of the inactive holder
			for(var i = camClone.transform.childCount; i-- != 0; )
				DestroyImmediate(camClone.transform.GetChild(i).gameObject);

			// TrackedPoseDriver last: components that require it must be removed first
			foreach(var component in camClone.GetComponents<Behaviour>()) {
				var typeName = component.GetType().Name;
				if(typeName != "TrackedPoseDriver" && CameraBehavioursToDestroy.Contains(typeName)) DestroyImmediate(component);
			}
			foreach(var component in camClone.GetComponents<Behaviour>())
				if(component.GetType().Name == "TrackedPoseDriver") DestroyImmediate(component);

			camClone.transform.SetParent(transform, false);


			//Cloning post process stuff to make it controlable on a per camera basis
			//BloomShite.InstantiateBloomForCamera(UCamera).tag = null;
			//typeof(VisualEffectsController)
			//.GetField("_depthTextureEnabled", BindingFlags.Instance | BindingFlags.NonPublic)
			//.SetValue(camClone.GetComponent<VisualEffectsController>(), new BoolSO() { value = UCamera.depthTextureMode != DepthTextureMode.None });



			worldCam = new GameObject("WorldCam").AddComponent<PositionableCam>();
			worldCam.transform.parent = camClone.transform;

			settings = new CameraSettings(this);
			settings.Load(loadConfig);


			middlewares = new[] {
				MakeMiddleware<Multiplayer>(),
				MakeMiddleware<FPSLimiter>(),
				MakeMiddleware<Smoothfollow>(),
				MakeMiddleware<ModmapExtensions>(),
				MakeMiddleware<Follow360>(),
				MakeMiddleware<MovementScriptProcessor>(),
				MakeMiddleware<VMCAvatar>()
			};

			camClone.AddComponent<CamPostProcessor>().Init(this);
		}

		private IMHandler MakeMiddleware<T>() where T : CamMiddleware, IMHandler {
			return gameObject.AddComponent<T>().Init(this);
		}

		internal float timeSinceLastRender { get; private set; } = 0f;

#if FPSCOUNT
		int renderedFrames = 0;
		System.Diagnostics.Stopwatch sw = null;
#endif
		private void LateUpdate() {
			timeSinceLastRender += Time.deltaTime;

			if(!UCamera || !renderTexture || middlewares == null)
				return;
#if FPSCOUNT
			if(sw == null) {
				sw = new System.Diagnostics.Stopwatch();
				sw.Start();
			}
#endif

			PrepareMiddlewaredRender(renderRequested);
#if FPSCOUNT
			if(sw.ElapsedMilliseconds > 500) {
				Console.WriteLine("Rendered FPS for {1}: {0}", renderedFrames * 2, name);
				renderedFrames = 0;
				sw.Restart();
			}
#endif
		}

		bool renderRequested = false;

		/// <summary>
		/// Makes sure that the camera renders this frame, no matter what its FPS limit is.
		///
		/// This used to render right away. With URP that is an entire extra run of the pipeline (XR setup included)
		/// outside of the frame, and not needed since the desktop view is only drawn once all our cameras have rendered.
		/// </summary>
		internal void RequestRender() => renderRequested = true;

		private void PrepareMiddlewaredRender(bool forceRender) {
			foreach(var t in middlewares) {
				if(!t.Pre() && !forceRender)
					return;
			}

			transformchain.Calculate();
			UCamera.enabled = true;
			renderRequested = false;
		}

		internal void PostprocessCompleted() {
			UCamera.enabled = false;
			timeSinceLastRender = 0f;

			foreach(var t in middlewares)
				t.Post();
#if FPSCOUNT
			renderedFrames++;
#endif
		}

		private void OnEnable() {
			// Force a render here so we dont end up with a stale image after having just enabled this camera
			RequestRender();
			if(previewImage != null)
				previewImage.gameObject.SetActive(true);
			ShowWorldCamIfNecessary();
		}

		private void OnDisable() {
			if(previewImage != null)
				previewImage.gameObject.SetActive(false);

			ShowWorldCamIfNecessary();
		}

		internal bool destroying { get; private set; } = false;
		private void OnDestroy() {
			destroying = true;
			gameObject.SetActive(false);

			if(!ReferenceEquals(UCamera, null))
				DesktopRenderScale.Unregister(UCamera);

			if(previewImage != null) Destroy(previewImage.gameObject);
			if(shield != null) Destroy(shield.gameObject);

			if(renderTexture != null) {
				if(UCamera) UCamera.targetTexture = null;

				renderTexture.Release();
				Destroy(renderTexture);
				renderTexture = null;
			}

			if(displayTexture != null) {
				displayTexture.Release();
				Destroy(displayTexture);
				displayTexture = null;
			}

			Destroy(gameObject);
		}
	}
}
