using System;
using Cysharp.Threading.Tasks;
using Nox.CCK.Mods.Cores;
using Nox.CCK.Mods.Events;
using Nox.CCK.Mods.Initializers;
using Nox.CCK.Utils;
using Nox.Instances;
using Nox.UI;
using Nox.UI.Declarative;
using Nox.UI.Widgets;
using Nox.Worlds.Runtime.Clients.Widgets;

namespace Nox.Worlds.Runtime.Clients {
	public class Client : IClientModInitializer {
		static internal IUiAPI UiAPI
			=> Main.Instance?.CoreAPI?.ModAPI?
				.GetMod("ui")
				?
				.GetInstance<IUiAPI>();

		static internal IInstanceAPI InstanceAPI
			=> Main.Instance?.CoreAPI?.ModAPI
				?.GetMod("instances")
				?.GetInstance<IInstanceAPI>();

		public static T GetAsset<T>(ResourceIdentifier path) where T : UnityEngine.Object
			=> Main.Instance?.CoreAPI?.AssetAPI != null
				? Main.Instance.CoreAPI.AssetAPI.GetAsset<T>(path)
				: null;


		public static UniTask<T> GetAssetAsync<T>(ResourceIdentifier path) where T : UnityEngine.Object
			=> Main.Instance?.CoreAPI?.AssetAPI != null
				? Main.Instance.CoreAPI.AssetAPI.GetAssetAsync<T>(path)
				: UniTask.FromResult<T>(null);

		private EventSubscription[] _events = Array.Empty<EventSubscription>();

		internal static Client Instance;
		internal IClientModCoreAPI CoreAPI;

		private uint[] _documents = Array.Empty<uint>();

		internal IWidgetGenerator HomeWidgetGenerator;

		public void OnInitializeClient(IClientModCoreAPI api) {
			Instance = this;
			CoreAPI = api;

			var documents = UiAPI?.Documents;

			if (documents != null) {
				HomeWidgetGenerator = HomeWidget.Generator();
				_documents = new[] {
					documents.Register(new DocumentGenerator(WorldDocument.Create)),
					documents.Register(HomeWidgetGenerator)
				};
			}

			_events = new[] {
				CoreAPI.EventAPI.Subscribe("user_update", _ => HomeWidgetGenerator?.Changed.Invoke())
			};
		}

		public void OnDisposeClient() {
			foreach (var document in _documents)
				UiAPI?.Documents?.Unregister(document);

			foreach (var e in _events)
				CoreAPI.EventAPI.Unsubscribe(e);
			_events = Array.Empty<EventSubscription>();
			CoreAPI = null;
			Instance = null;
		}
	}
}
