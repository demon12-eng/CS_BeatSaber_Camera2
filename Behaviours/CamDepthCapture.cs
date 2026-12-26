using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Camera2.Behaviours {
	/*
	 * Transparency keys the background out using the depth texture. URP only keeps that one alive while the camera is
	 * rendering and points _CameraDepthTexture to a black texture afterwards, so by the time we get to post process it
	 * would be gone. This takes a copy of it while it still exists
	 */
	class CamDepthCapture : ScriptableRenderPass, IDisposable {
		class PassData {
			public TextureHandle depth;
			public RenderTexture copy;
		}

		readonly Camera camera;
		RenderTexture copy;
		bool isCaptured;

		public CamDepthCapture(Camera camera) {
			this.camera = camera;

			renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
			ConfigureInput(ScriptableRenderPassInput.Depth);
		}

		public void Enqueue(RenderTexture target) {
			isCaptured = false;

			if(copy == null || copy.width != target.width || copy.height != target.height) {
				Dispose();
				copy = new RenderTexture(target.width, target.height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear) {
					name = "Cam2_Depth",
					filterMode = FilterMode.Point
				};
			}

			camera.GetUniversalAdditionalCameraData().scriptableRenderer?.EnqueuePass(this);
		}

		public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData) {
			// Would our camera get culled entirely, URP leaves the pass queued up for whichever camera is next (Possibly the HMD)
			if(frameData.Get<UniversalCameraData>().camera != camera)
				return;

			var depth = frameData.Get<UniversalResourceData>().cameraDepthTexture;
			if(!depth.IsValid() || copy == null)
				return;

			using(var builder = renderGraph.AddUnsafePass<PassData>("Camera2 Depth", out var passData)) {
				passData.depth = depth;
				passData.copy = copy;

				builder.UseTexture(depth);
				// Nothing inside of the graph uses our copy
				builder.AllowPassCulling(false);
				builder.SetRenderFunc((PassData data, UnsafeGraphContext context) => {
					CommandBufferHelpers.GetNativeCommandBuffer(context.cmd).Blit(data.depth, data.copy);
				});
			}

			isCaptured = true;
		}

		/// <summary>
		/// The depth of the frame that was just rendered, null if there is none
		/// </summary>
		public RenderTexture Take() {
			var x = isCaptured ? copy : null;
			isCaptured = false;
			return x;
		}

		public void Dispose() {
			isCaptured = false;

			if(copy == null)
				return;

			copy.Release();
			UnityEngine.Object.Destroy(copy);
			copy = null;
		}
	}
}
