using BeatSaberMarkupLanguage.Util;
using Camera2.Compat;
using Camera2.Managers;
using Camera2.Utils;
using HarmonyLib;
using IPA;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using IPALogger = IPA.Logging.Logger;

namespace Camera2 {
	[Plugin(RuntimeOptions.SingleStartInit)]
	public class Plugin {
		internal static Plugin Instance { get; private set; }
		internal static IPALogger Log { get; private set; }

		internal static Harmony harmony { get; private set; }

		internal static Material ShaderMat_LuminanceKey;
		internal static Material ShaderMat_Outline;
		internal static Shader Shader_VolumetricBlit;

		[Init]
		/// <summary>
		/// Called when the plugin is first loaded by IPA (either when the game starts or when the plugin is enabled if it starts disabled).
		/// [Init] methods that use a Constructor or called before regular methods like InitWithConfig.
		/// Only use [Init] with one Constructor.
		/// </summary>
		public void Init(IPALogger logger) {
			Instance = this;
			Log = logger;

			Log.Info("Camera2 loaded");
			Try("Loading shaders", LoadShaders);
		}

		internal static void LoadShaders() {
			void LoadNormalShaders(AssetBundle bundle) {
				if(bundle == null)
					throw new Exception("The AssetBundle could not be loaded");

				var broken = new List<string>();

				Shader Load(string name) {
					var shader = bundle.LoadAsset<Shader>(name);

					if(shader == null)
						broken.Add($"{name} (Missing)");
					else if(!shader.isSupported)
						broken.Add($"{name} (Unsupported)");

					return shader;
				}

				Material LoadMaterial(string name) {
					var shader = Load(name);
					return shader == null ? null : new Material(shader);
				}

				ShaderMat_LuminanceKey = LoadMaterial("luminancekey.shader");
				ShaderMat_Outline = LoadMaterial("texouline.shader");
				Shader_VolumetricBlit = Load("volumetricblit.shader");
				bundle.Unload(false);

				if(broken.Count > 0)
					Log.Error($"Some shaders do not work with Unity {Application.unityVersion}: {string.Join(", ", broken)}");
			}

#if !DEV
			using(var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Camera2.Shaders.camera2utils"))
				LoadNormalShaders(AssetBundle.LoadFromStream(stream));
#else
			LoadNormalShaders(AssetBundle.LoadFromFile(@"D:\Unity Shit\Projects\AssetBundlePacker\Assets\StreamingAssets\camera2utils"));
#endif
		}

		/// <summary>
		/// Runs one part of the startup so that a failure in it doesnt take everything after it down as well.
		/// Needs to be its own method, as missing types already throw when the method that uses them is entered
		/// </summary>
		static void Try(string what, Action action) {
			try {
				action();
			} catch(Exception ex) {
				Log.Error($"{what} failed: {ex.GetBaseException().Message}");
				Log.Error(ex);
			}
		}

		[OnStart]
		public void OnApplicationStart() {
			harmony = new Harmony("Kinsi55.BeatSaber.Cam2");

			GamePatches.Apply(harmony);
			Try("Creating the compatibility report", CompatReport.Log);

			Try("Loading movement scripts", LoadMovementScripts);
			//GlobalFPSCap.Init();

			Try("Watching for scene changes", WatchScenes);

			// Marinate the Reflection stuff off-thread so the loading of cameras later is less blocking
			Task.Run(() => {
				Try("SongCore integration", SongCoreCompat.Reflect);
				Try("CustomNotes integration", CustomNotesUtil.Reflect);
				Try("ScoreSaber integration", RegisterScoreSaber);
			});

			Try("Waiting for the menu", WatchMenu);
		}

		static void LoadMovementScripts() => MovementScriptManager.LoadMovementScripts();

		static void WatchScenes() => SceneManager.activeSceneChanged += SceneUtil.OnActiveSceneChanged;

		static void RegisterScoreSaber() {
			if(ScoresaberUtil.Reflect())
				SDK.ReplaySources.Register(new ScoresaberUtil.SSReplaySource());
		}

		static void WatchMenu() {
			MainMenuAwaiter.MainMenuInitializing += delegate {
				Try("Startup fallback", CameraStartup.RunIfHookDoesnt);
				Try("Adding the settings to the menu", InitUI);
			};
		}

		static void InitUI() => UI.SpaghettiUI.Init();

		[OnExit]
		public void OnApplicationQuit() {
			harmony?.UnpatchSelf();
		}
	}

#if DEBUG
	public static class lol {
		public static string GetPath(this Transform current) {
			if(current.parent == null)
				return "/" + current.name;
			return current.parent.GetPath() + "/" + current.name;
		}
	}
#endif
}
