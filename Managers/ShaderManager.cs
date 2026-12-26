using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Camera2.Managers {
	static class ShaderManager {
		public class LoadedShader {
			public readonly string assetBundlePath;
			public readonly string shaderName;
			public readonly Material shaderMat;

			public readonly IReadOnlyDictionary<string, int> propIds;

			public LoadedShader(string assetBundlePath, string shaderName) {
				if(!File.Exists(assetBundlePath))
					throw new FileNotFoundException();

				this.assetBundlePath = assetBundlePath;
				this.shaderName = shaderName;

				var b = AssetBundle.LoadFromFile(assetBundlePath);

#if DEBUG
				Plugin.Log.Warn("Loaded assetbundle from path " + assetBundlePath);
#endif
				var shader = b.LoadAsset(shaderName);

				shaderMat = shader is Material mat ? mat :
						shader is Shader sha ? new Material(sha) : 
						null;

				if(shaderMat != null) {
					var properties = new Dictionary<string, int>();

					var s = shaderMat.shader;

					for(var i = s.GetPropertyCount(); i-- != 0; )
						properties[s.GetPropertyName(i)] = s.GetPropertyNameId(i);

					this.propIds = properties;
				} else {
					b.Unload(true);
					throw new KeyNotFoundException();
				}

				b.Unload(shader == null);
			}
		}

		static Shader _previewShader;

		/// <summary>
		/// The shader for the screens that show the image of a camera ingame. Can be null.
		/// </summary>
		public static Shader previewShader {
			get {
				if(_previewShader == null)
					_previewShader = LoadPreviewShader();

				return _previewShader;
			}
		}

		/*
		 * Shaders/camera2preview is an AssetBundle by iPixelGalaxy, from the SlopSaber fork of Camera2 (MIT):
		 * https://github.com/SlopSaber/CS_BeatSaber_Camera2 (Source: Shaders/VolumetricBlitURP.shader, Commit 70f299b)
		 *
		 * The VolumetricBlit in camera2utils has a pass for the front and one for the (mirrored) back. URP only ever draws
		 * the first pass of those, so the back was missing. This one does both in a single pass, and is built with the
		 * Unity version the game uses. The one in camera2utils remains as the fallback.
		 */
		static Shader LoadPreviewShader() {
			try {
				using(var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Camera2.Shaders.camera2preview")) {
					var bundle = stream == null ? null : AssetBundle.LoadFromStream(stream);

					if(bundle != null) {
						var shader = bundle.LoadAsset<Shader>("assets/volumetricblit.shader");
						bundle.Unload(false);

						if(shader != null && shader.isSupported)
							return shader;
					}
				}

				Plugin.Log.Warn("The shader for the ingame camera preview is not usable, falling back to the old one");
			} catch(Exception ex) {
				Plugin.Log.Warn("Failed to load the shader for the ingame camera preview, falling back to the old one:");
				Plugin.Log.Warn(ex);
			}

			if(Plugin.Shader_VolumetricBlit != null && Plugin.Shader_VolumetricBlit.isSupported)
				return Plugin.Shader_VolumetricBlit;

			return Shader.Find("Unlit/Texture");
		}

		static readonly Dictionary<string, LoadedShader> loadedShaderMats = new Dictionary<string, LoadedShader>();

		static string GetShaderKey(string assetBundlePath, string shaderName) => $"{assetBundlePath}:{shaderName}";


		// Loading custom shaders was never enabled in Camera2, so this returns null unless it already is loaded
		public static LoadedShader GetOrLoadShader(string assetBundlePath, string shaderName, bool reload = false) {
			var key = GetShaderKey(assetBundlePath, shaderName);

			if(loadedShaderMats.TryGetValue(key, out var loadedShader)) {
				if(!reload)
					return loadedShader;

				UnityEngine.Object.Destroy(loadedShader.shaderMat);
			}

			return null;
			//return loadedShaderMats[key] = new LoadedShader(assetBundlePath, shaderName);
		}

		public static void Reload() {
			foreach(var shader in loadedShaderMats.Values.ToArray())
				GetOrLoadShader(shader.assetBundlePath, shader.shaderName, true);
		}
	}
}
