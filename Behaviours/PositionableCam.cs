using Camera2.Managers;
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;

namespace Camera2.Behaviours {
	class PositionableCam : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler {
		private static readonly int MainTex = Shader.PropertyToID("_MainTex");

		public Cam2 cam { get; private set; }

		private GameObject camOrigin;
		private GameObject camPreview;
		private Material viewMaterial;

		//private static Material hoverMaterial = new Material(Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(m => m.name == "HandleHologram"));
		//private static Material normalMaterial = new Material(Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(m => m.name == "MenuShockwave"));
		private static Material hoverMaterial;
		private static Material normalMaterial;

		private MeshRenderer renderer;

		public void Awake() {
			if(normalMaterial == null) {
				normalMaterial = CreateMarkerMaterial(Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(m => m.name == "MenuShockwave"));
				if(normalMaterial.HasProperty("_Color"))
					normalMaterial.color = new Color(255, 255, 175, 0.7f);
			}

			if(hoverMaterial == null) {
				var hoverShader = Shader.Find("Hidden/Internal-DepthNormalsTexture");
				hoverMaterial = hoverShader != null ? new Material(hoverShader) : CreateMarkerMaterial(null);
			}

			DontDestroyOnLoad(gameObject);

			camOrigin = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
			camOrigin.transform.parent = transform;

			camOrigin.transform.localScale = new Vector3(0.08f, 0.08f, 0.2f);
			camOrigin.transform.localPosition = new Vector3(0, 0, -(camOrigin.transform.localScale.x * .3f));
			camOrigin.transform.localEulerAngles = new Vector3(90f, 0, 0);

			renderer = camOrigin.GetComponent<MeshRenderer>();
			renderer.sharedMaterial = normalMaterial;
			renderer.shadowCastingMode = ShadowCastingMode.Off;

			camPreview = GameObject.CreatePrimitive(PrimitiveType.Quad);
			Destroy(camPreview.GetComponent<Collider>());
			camPreview.transform.parent = transform;

			var previewRenderer = camPreview.GetComponent<MeshRenderer>();
			previewRenderer.shadowCastingMode = ShadowCastingMode.Off;

			var previewShader = ShaderManager.previewShader;
			if(previewShader != null)
				previewRenderer.sharedMaterial = viewMaterial = new Material(previewShader);
			else // The camera can still be grabbed and moved, there is just nothing to show its image with
				previewRenderer.enabled = false;
		}

		// If anything in here was to throw, the camera would not load at all just because of how its marker looks
		static Material CreateMarkerMaterial(Material template) {
			if(template != null)
				return new Material(template);

			var shader = Shader.Find("Unlit/Color") ?? Shader.Find("UI/Default");

			return shader != null ? new Material(shader) : new Material(Canvas.GetDefaultCanvasMaterial());
		}

		void OnDestroy() {
			// The other two materials are shared between all cameras
			if(viewMaterial != null)
				Destroy(viewMaterial);
		}

		public void SetSource(Cam2 cam) {
			this.cam = cam;

			if(viewMaterial != null)
				viewMaterial.SetTexture(MainTex, cam.displayTexture);
			SetPreviewPositionAndSize();
		}

		public void SetPreviewPositionAndSize(bool small = true) {
			var size = small ? cam.settings.previewScreenSize : Math.Min(cam.settings.previewScreenSize * 2f, 4);

			if(cam.UCamera.aspect > 1f) {
				camPreview.transform.localScale = new Vector3(size, size / cam.UCamera.aspect, 1);
			} else {
				camPreview.transform.localScale = new Vector3(size * cam.UCamera.aspect, size, 1);
			}

			if(cam.settings.worldCamUnderScreen) {
				camOrigin.transform.localScale = new Vector3(0.08f, 0.08f, 0.2f);
			} else {
				camOrigin.transform.localScale = new Vector3(0.04f, 0.05f, 0.1f);
			}

			camPreview.transform.localPosition = new Vector3(
				0, 
				cam.settings.worldCamUnderScreen ? 0.15f + (camPreview.transform.localScale.y / 2f) : 0, 
				camOrigin.transform.localPosition.z / 2
			);
		}

		public void OnPointerClick(PointerEventData eventData) {
			if(!(eventData.currentInputModule is VRUIControls.VRInputModule))
				return;

			CamPositioner.BeingDragCamera(cam);
		}

		public void OnPointerEnter(PointerEventData eventData) {
			renderer.sharedMaterial = hoverMaterial;
		}

		public void OnPointerExit(PointerEventData eventData) {
			renderer.sharedMaterial = normalMaterial;
		}
	}
}
