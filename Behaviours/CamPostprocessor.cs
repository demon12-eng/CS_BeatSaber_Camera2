using Camera2.Configuration;
using Camera2.Interfaces;
using Camera2.Managers;
using Camera2.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace Camera2.Behaviours {
	class Settings_Shader {
		public string assetBundlePath = "";
		public string shaderName = "";

		public readonly Dictionary<string, float> properties = new Dictionary<string, float>();
	}

	class Settings_PostProcessing : CameraSubSettings {
		public float transparencyThreshold = 0f;

		private bool _forceDepthTexture = false;
		public bool forceDepthTexture {
			get => _forceDepthTexture;
			set {
				_forceDepthTexture = value;
				settings.cam.UpdateDepthTextureActive();
			}
		}

		public Settings_Shader[] shaders = new Settings_Shader[0];
	}

	class CamPostProcessor : MonoBehaviour {
		private static readonly int Threshold = Shader.PropertyToID("_Threshold");
		private static readonly int HasDepth = Shader.PropertyToID("_HasDepth");
		private static readonly int CameraDepthTexture = Shader.PropertyToID("_CameraDepthTexture");

		protected Cam2 cam;
		protected CameraSettings settings => cam.settings;

		public void Init(Cam2 cam) {
			this.cam = cam;
		}

		static CommandBuffer cmd;
		static readonly List<RenderTexture> temporaries = new List<RenderTexture>();

		// URP never calls OnRenderImage, so we post process the cameras output once it is done rendering
		void OnEnable() {
			// Unity does not allow creating this while the component is being constructed
			cmd ??= new CommandBuffer() { name = "Camera2 PostProcessing" };

			hasFailed = false;

			RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
			RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
		}

		void OnDisable() {
			RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
			RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;

			depthCapture?.Dispose();
			depthCapture = null;
		}

		CamDepthCapture depthCapture;
		bool hasFailed = false;

		/*
		 * Both of these are called from the middle of URPs render loop, which does not expect an exception here: It would
		 * abort the entire frame, HMD included. So no matter what goes wrong, it may never leave these
		 */
		void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera) {
			if(cam == null || camera != cam.UCamera || hasFailed)
				return;

			try {
				// The depth is only of interest for deciding what is transparent
				if(cam.renderTexture == null || settings.PostProcessing.transparencyThreshold == 0f || cam.UCamera.depthTextureMode == DepthTextureMode.None)
					return;

				depthCapture ??= new CamDepthCapture(cam.UCamera);
				depthCapture.Enqueue(cam.renderTexture);
			} catch(Exception ex) {
				Failed(ex);
			}
		}

		void OnEndCameraRendering(ScriptableRenderContext context, Camera camera) {
			if(cam == null || camera != cam.UCamera)
				return;

			try {
				if(cam.renderTexture != null && cam.displayTexture != null)
					Process(cam.renderTexture, cam.displayTexture);

				if(cmd.sizeInBytes != 0) {
					// Material properties are shared between cameras, so the commands need to go out before the next camera changes them
					context.ExecuteCommandBuffer(cmd);
					context.Submit();
				}
			} catch(Exception ex) {
				Failed(ex);
			}

			cmd.Clear();

			foreach(var temp in temporaries)
				RenderTexture.ReleaseTemporary(temp);
			temporaries.Clear();

			try {
				cam.PostprocessCompleted();
			} catch(Exception ex) {
				if(!hasLoggedMiddlewareError)
					Plugin.Log.Error(ex);
				hasLoggedMiddlewareError = true;
			}
		}

		bool hasLoggedMiddlewareError = false;

		// Would otherwise be logged for every single frame
		void Failed(Exception ex) {
			if(!hasFailed) {
				Plugin.Log.Error($"Post processing of Camera {cam.name} failed, showing it unprocessed:");
				Plugin.Log.Error(ex);
			}

			hasFailed = true;
		}

		static bool IsUsable(Material mat) => mat != null && mat.shader != null && mat.shader.isSupported;

		void Process(RenderTexture source, RenderTexture target) {
			var desc = target.descriptor;

			RenderTexture main = source;

			void Apply(Material mat) {
				var temp = RenderTexture.GetTemporary(desc);
				temporaries.Add(temp);
				if(mat != null)
					cmd.Blit(main, temp, mat);
				else
					cmd.Blit(main, temp);

				main = temp;
			}

			if(hasFailed || !IsUsable(Plugin.ShaderMat_LuminanceKey)) {
				/*
				 * The game uses the alpha channel for its bloom, so shown as is most of the image would be transparent.
				 * Making it opaque is what the shader is there for, without it we can get the same by copying the image
				 * through a format that has no alpha
				 */
				desc.colorFormat = RenderTextureFormat.RGB111110Float;
				Apply(null);
				cmd.Blit(main, target);
				return;
			}

			var depth = depthCapture?.Take();

			Plugin.ShaderMat_LuminanceKey.SetFloat(Threshold, settings.PostProcessing.transparencyThreshold);
			Plugin.ShaderMat_LuminanceKey.SetFloat(HasDepth, depth != null ? 1 : 0);

			if(settings.PostProcessing.shaders != null) foreach(var shader in settings.PostProcessing.shaders) {
				var loadedShader = ShaderManager.GetOrLoadShader(shader.assetBundlePath, shader.shaderName);
				if(loadedShader == null || !IsUsable(loadedShader.shaderMat))
					continue;

				var shaderMat = loadedShader.shaderMat;

				foreach(var prop in shader.properties) {
					if(!loadedShader.propIds.TryGetValue(prop.Key, out var propId))
						continue;

					shaderMat.SetFloat(propId, prop.Value);
				}

				Apply(shaderMat);
			}

			if(depth != null)
				cmd.SetGlobalTexture(CameraDepthTexture, depth);

			var showOutline = cam.isCurrentlySelectedInSettings && IsUsable(Plugin.ShaderMat_Outline);

			// The last effect goes right to the image that is shown, which saves copying the entire thing once more
			if(showOutline)
				Apply(Plugin.ShaderMat_LuminanceKey);
			else
				cmd.Blit(main, target, Plugin.ShaderMat_LuminanceKey);

			// Same as URP leaves it behind
			if(depth != null)
				cmd.SetGlobalTexture(CameraDepthTexture, Texture2D.blackTexture);

			if(showOutline)
				cmd.Blit(main, target, Plugin.ShaderMat_Outline);
		}
	}

	//static class UnityMotionBlur {
	//	static readonly int SID_MainTex_TexelSize = Shader.PropertyToID("_MainTex_TexelSize");
	//	static readonly int SID_CameraMotionVectorsTexture_TexelSize = Shader.PropertyToID("_CameraMotionVectorsTexture_TexelSize");
	//	static readonly int SID_VelocityTex_TexelSize = Shader.PropertyToID("_VelocityTex_TexelSize");
	//	static readonly int SID_NeighborMaxTex_TexelSize = Shader.PropertyToID("_NeighborMaxTex_TexelSize");
	//	static readonly int SID_VelocityScale = Shader.PropertyToID("_VelocityScale");
	//	static readonly int SID_TileMaxLoop = Shader.PropertyToID("_TileMaxLoop");
	//	static readonly int SID_TileMaxOffs = Shader.PropertyToID("_TileMaxOffs");
	//	static readonly int SID_MaxBlurRadius = Shader.PropertyToID("_MaxBlurRadius");
	//	static readonly int SID_RcpMaxBlurRadius = Shader.PropertyToID("_RcpMaxBlurRadius");
	//	static readonly int SID_LoopCount = Shader.PropertyToID("_LoopCount");

	//	enum Pass : int {
	//		VelocitySetup,
	//		TileMax1,
	//		TileMax2,
	//		TileMaxV,
	//		NeighborMax,
	//		Reconstruction
	//	}

	//	static float settings_shutterAngle = 270f;
	//	static float settings_sampleCount = 10;

	//	public static void Apply(RenderTexture src, RenderTexture dest, Camera camera) {
	//		Plugin.ShaderMat_UnityMotionBlur.SetFloatArray(SID_MainTex_TexelSize, new [] { src.texelSize.x, src.texelSize.y });
	//		Plugin.ShaderMat_UnityMotionBlur.SetFloatArray(SID_CameraMotionVectorsTexture_TexelSize, new [] { camera.velocity.x, src.texelSize.y });
	//		Plugin.ShaderMat_UnityMotionBlur.SetFloatArray(SID_VelocityTex_TexelSize, new [] { camera.velocity.x, camera.velocity.y, camera.velocity.z });
	//		Plugin.ShaderMat_UnityMotionBlur.SetFloatArray(SID_NeighborMaxTex_TexelSize, new [] { src.texelSize.x, src.texelSize.y });


	//		const float kMaxBlurRadius = 5f;
	//		var vectorRTFormat = RenderTextureFormat.RGHalf;
	//		var packedRTFormat = RenderTextureFormat.ARGB2101010;

	//		// Calculate the maximum blur radius in pixels.
	//		int maxBlurPixels = (int)(kMaxBlurRadius * src.height / 100);

	//		// Calculate the TileMax size.
	//		// It should be a multiple of 8 and larger than maxBlur.
	//		int tileSize = ((maxBlurPixels - 1) / 8 + 1) * 8;

	//		// Pass 1 - Velocity/depth packing
	//		var velocityScale = settings_shutterAngle / 360f; //settings.shutterAngle
	//		Plugin.ShaderMat_UnityMotionBlur.SetFloat(SID_VelocityScale, velocityScale);
	//		Plugin.ShaderMat_UnityMotionBlur.SetFloat(SID_MaxBlurRadius, maxBlurPixels);
	//		Plugin.ShaderMat_UnityMotionBlur.SetFloat(SID_RcpMaxBlurRadius, 1f / maxBlurPixels);

	//		var vbuffer = RenderTexture.GetTemporary(src.width, src.height, 0, packedRTFormat);
	//		Graphics.Blit(vbuffer, vbuffer, Plugin.ShaderMat_UnityMotionBlur, (int)Pass.VelocitySetup);

	//		// Pass 2 - First TileMax filter (1/2 downsize)
	//		var tile2 = RenderTexture.GetTemporary(src.width / 2, src.height / 2, 0, vectorRTFormat);
	//		Graphics.Blit(vbuffer, tile2, Plugin.ShaderMat_UnityMotionBlur, (int)Pass.TileMax1);

	//		// Pass 3 - Second TileMax filter (1/2 downsize)
	//		var tile4 = RenderTexture.GetTemporary(src.width / 4, src.height / 4, 0, vectorRTFormat);
	//		Graphics.Blit(tile2, tile4, Plugin.ShaderMat_UnityMotionBlur, (int)Pass.TileMax2);
	//		RenderTexture.ReleaseTemporary(tile2);

	//		// Pass 4 - Third TileMax filter (1/2 downsize)
	//		var tile8 = RenderTexture.GetTemporary(src.width / 8, src.height / 8, 0, vectorRTFormat);
	//		Graphics.Blit(tile4, tile8, Plugin.ShaderMat_UnityMotionBlur, (int)Pass.TileMax2);
	//		RenderTexture.ReleaseTemporary(tile4);

	//		// Pass 5 - Fourth TileMax filter (reduce to tileSize)
	//		var tileMaxOffs = Vector2.one * (tileSize / 8f - 1f) * -0.5f;
	//		Plugin.ShaderMat_UnityMotionBlur.SetVector(SID_TileMaxOffs, tileMaxOffs);
	//		Plugin.ShaderMat_UnityMotionBlur.SetFloat(SID_TileMaxLoop, (int)(tileSize / 8f));

	//		var tile = RenderTexture.GetTemporary(src.width / tileSize, src.height / tileSize, 0, vectorRTFormat);
	//		Graphics.Blit(tile8, tile, Plugin.ShaderMat_UnityMotionBlur, (int)Pass.TileMaxV);
	//		RenderTexture.ReleaseTemporary(tile8);

	//		// Pass 6 - NeighborMax filter
	//		int neighborMaxWidth = src.width / tileSize;
	//		int neighborMaxHeight = src.height / tileSize;
	//		var neighborMax = RenderTexture.GetTemporary(neighborMaxWidth, neighborMaxHeight, 0, vectorRTFormat);
	//		Graphics.Blit(tile, neighborMax, Plugin.ShaderMat_UnityMotionBlur, (int)Pass.NeighborMax);
	//		RenderTexture.ReleaseTemporary(tile);

	//		// Pass 7 - Reconstruction pass
	//		Plugin.ShaderMat_UnityMotionBlur.SetFloat(SID_LoopCount, Mathf.Clamp(settings_sampleCount / 2, 1, 64));
	//		Graphics.Blit(src, dest, Plugin.ShaderMat_UnityMotionBlur, (int)Pass.Reconstruction);

	//		RenderTexture.ReleaseTemporary(vbuffer);
	//		RenderTexture.ReleaseTemporary(neighborMax);
	//	}
	//}
}
