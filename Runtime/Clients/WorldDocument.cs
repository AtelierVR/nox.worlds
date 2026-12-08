using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Nox.Assets;
using Nox.CCK.Mods.Events;
using Nox.CCK.Convertors;
using Nox.CCK.Search;
using Nox.CCK.Network.Assets;
using Nox.CCK.Users;
using Nox.CCK.Utils;
using Nox.CCK.Worlds;
using Nox.Instances;
using Nox.Network.Assets;
using Nox.Sessions;
using Nox.UI.Declarative;
using Nox.UI.Declarative.Layouts;
using UnityEngine;

namespace Nox.Worlds.Runtime.Clients {
	public sealed class WorldDocument : UiDocument {
		internal WorldDocument(IContext context) : base(context) { }

		public static string GetStaticKey()
			=> "world";

		internal static IDocument Create(IContext context)
		  => context?.Path == GetStaticKey()
			  ? new WorldDocument(context).Build()
		   : null;

		public override string Path
			=> GetStaticKey();

		private const float SideWidth = 420f;

		private IContext _context;
		private Dictionary<string, object> _arguments = new();
		private Identifier _identifier;
		private bool _loading;
		private bool _error;
		private bool _hasIdentifier;
		private bool _busy;
		private bool _isFavorite;
		private bool _favoriteKnown;
		private bool _favoriteHover;
		private bool _cacheHover;
		private bool _cacheRunning;
		private float _cacheProgress;
		private bool _homeHover;
		private bool _subscribed;
		private int _fetchToken;
		private int _instancesToken;

		private IInstance[] _instances = Array.Empty<IInstance>();

		private CancellationTokenSource _instancesCts;

		private EventSubscription[] _events = Array.Empty<EventSubscription>();

		public IWorld World { get; private set; }

		public IAssetFile Asset { get; private set; }

		public uint Release { get; private set; } = AssetIdentifierExtensions.DEFAULT_VERSION;

		public override UiNode Render(IContext context) {
			_context = context;
			Subscribe();
			ApplyArguments(context);

			return Ui.Row(
				Ui.Props(
					("gap", "@dimen/gap-xl"),
					("width", "fill"),
					("height", "fill")
				),
				ProfileColumn(),
				AboutColumn(),
				InstancesColumn()
			);
		}

		#region Lifecycle

		public override void Dispose() {
			Unsubscribe();
			_instancesCts?.Cancel();
			_instancesCts?.Dispose();
			_instancesCts = null;
			_context = null;
			_arguments = null;
			World = null;
			Asset = null;
			_instances = Array.Empty<IInstance>();
		}

		private void Subscribe() {
			if (_subscribed)
				return;

			var events = Main.Instance?.CoreAPI?.EventAPI;
			if (events == null)
				return;

			_subscribed = true;
			_events = new[] {
				events.Subscribe("asset_cache_added", OnCacheChanged),
				events.Subscribe("asset_cache_download", OnCacheProgress),
				events.Subscribe("asset_cache_removed", OnCacheChanged),
				events.Subscribe("session_added", OnSessionChanged),
				events.Subscribe("session_removed", OnSessionChanged),
				events.Subscribe("session_state_changed", OnSessionChanged),
				events.Subscribe("user_update", OnUserChanged)
			};
		}

		private void Unsubscribe() {
			var events = Main.Instance?.CoreAPI?.EventAPI;

			if (events != null)
				foreach (var subscription in _events)
					events.Unsubscribe(subscription);

			_events = Array.Empty<EventSubscription>();
			_subscribed = false;
		}

		private void ApplyArguments(IContext context) {
			var arguments = context.Arguments;

			if (ReferenceEquals(_arguments, arguments))
				return;

			_arguments = arguments;

			Identifier? identifier = null;
			IWorld given = null;
			IAssetFile file = null;

			if (context.Has("world")) {
				given = context.Get<IWorld>("world");
				file = context.Get<IAssetFile>("asset");
			} else if (context.Has("identifier"))
				identifier = context.Get<object>("identifier") switch {
					string raw => Identifier.Parse(raw),
					Identifier parsed => parsed,
					_ => (Identifier?)null
				};
			else if (context.Has("id"))
				identifier = new Identifier(WorldIdentifierExtensions.WorldType, context.Get<uint>("id"), null, context.Get<string>("server"));
			if (identifier.HasValue) {
				Reset();

				_identifier = identifier.Value;
				_hasIdentifier = true;
				Release = identifier.Value.GetRelease();
				Fetch();
				return;
			}

			if (given != null) {
				Reset();

				_identifier = given.Identifier;
				_hasIdentifier = true;
				Release = given.Identifier.GetRelease();
				World = given;
				Asset = file;

				LoadFavorite().Forget();

				if (Asset == null)
					FetchAsset().Forget();

				RefreshInstancesAsync().Forget();
				return;
			}

			if (World != null)
				return;

			if (_hasIdentifier) {
				Fetch();
				return;
			}

			_error = true;
		}

		private void Reset() {
			World = null;
			Asset = null;
			_instances = Array.Empty<IInstance>();
			_error = false;
			_loading = false;
			_favoriteKnown = false;
			_isFavorite = false;
			_favoriteHover = false;
			_cacheHover = false;
			_cacheRunning = false;
			_cacheProgress = 0f;
			_homeHover = false;
		}

		private static bool Get<T>(object[] arguments, int index, out T value) {
			if (arguments.Length > index && arguments[index] is T typed) {
				value = typed;
				return true;
			}

			value = default;
			return false;
		}

		private void Fetch() {
			var identifier = _identifier;
			var token = ++_fetchToken;

			if (World == null) {
				_loading = true;
				_error = false;
			}

			Invalidate();
			FetchAsync(identifier, token).Forget();
		}

		private async UniTaskVoid FetchAsync(Identifier identifier, int token) {
			var world = Main.Instance != null
				? await Main.Instance.Fetch(identifier)
				: null;

			if (token != _fetchToken)
				return;

			_loading = false;
			_error = world == null;

			if (world == null) {
				Invalidate();
				return;
			}

			World = world;
			_favoriteKnown = false;
			Invalidate();
			LoadFavorite().Forget();
			RefreshInstancesAsync().Forget();

			var asset = Main.Instance != null
				? await Main.Instance.ResolveBundle(identifier)
				: null;

			if (token != _fetchToken)
				return;

			Asset = asset;
			Invalidate();
		}

		private async UniTaskVoid FetchAsset() {
			var identifier = _identifier;
			var token = _fetchToken;
			var asset = Main.Instance != null
				? await Main.Instance.ResolveBundle(identifier)
				: null;

			if (token != _fetchToken)
				return;

			Asset = asset;
			Invalidate();
		}

		private async UniTaskVoid LoadFavorite() {
			var world = World;
			if (world == null || Main.Instance?.Network == null)
				return;

			var group = await Main.Instance.Network.FindFavoriteGroup(world.Identifier);
			var favorite = group != null;

			if (_favoriteKnown && favorite == _isFavorite)
				return;

			_isFavorite = favorite;
			_favoriteKnown = true;
			Invalidate();
		}

		private void OnCacheChanged(EventData context)
			=> Invalidate();

		private void OnCacheProgress(EventData context) {
			if (Asset == null)
				return;

			if (!context.TryGet(1, out string hash) || hash != Asset.CacheKey())
				return;

			var running = context.TryGet(2, out bool flag) && flag;
			var progress = 0f;

			if (running)
				context.TryGet(3, out progress);

			_cacheProgress = progress;

			if (running == _cacheRunning)
				return;

			_cacheRunning = running;
			Invalidate();
		}

		private void OnSessionChanged(EventData context)
			=> Invalidate();

		private void OnUserChanged(EventData context)
			=> Invalidate();

		#endregion

		#region Layout

		private UiNode ProfileColumn()
			=> this.UseMemo(
				() => {
					var props = UiLayout.FluidSurface();
					props["width"] = SideWidth;
					props["height"] = "fill";
					props["padding"] = 0;
					props["gap"] = 0;
					props["align"] = "top-left";

					return Ui.Column(
						props,
						UiLayout.Profile(
							World?.BestImage(1f)?.Url,
							null,
							TitleNode(),
							IdentifierNode()
						)
					);
				},
				World,
				_loading,
				_error
			);

		private UiNode AboutColumn() {
			var boxes = new List<UiNode>(2);

			if (World != null)
				boxes.Add(ActionsBox());

			if (World != null && !string.IsNullOrEmpty(Description()))
				boxes.Add(DescriptionBox());

			var body = boxes.Count == 0
				? UiLayout.Body()
				: UiLayout.Body(
					Ui.Column(
						Ui.Props(
							("width", "fill"),
							("height", "auto"),
							("gap", "@dimen/gap-lg"),
							("align", "top-left")
						),
						boxes.ToArray()
					)
				);

			return UiLayout.Card(
				1f,
				UiLayout.Header(HeaderTitleNode(), "icons/globe.png"),
				body
			);
		}

		private UiNode InstancesColumn() {
			var props = UiLayout.FluidSurface();
			props["width"] = SideWidth;
			props["height"] = "fill";
			props["padding"] = 0;
			props["gap"] = 0;
			props["align"] = "top-left";

			return Ui.Column(
				props,
				UiLayout.Header(
					TextNode("@localizations/world.instances.title", UiLayout.TITLE_STYLE),
					"icons/location.png",
					UiLayout.HeaderIconAction("icons/refresh.png", RefreshInstances)
				),
				_instances.Length == 0
					? State("icons/location.png", "world.no_instances")
					: UiLayout.Body(InstancesContent())
			);
		}

		private UiNode InstancesContent() {
			var rows = new UiNode[_instances.Length];

			for (var i = 0; i < _instances.Length; i++)
				rows[i] = InstanceRow(_instances[i]);

			return Ui.Column(
				Ui.Props(
					("width", "fill"),
					("height", "auto"),
					("gap", "@dimen/gap"),
					("align", "top-left")
				),
				rows
			);
		}

		private UiNode InstanceRow(IInstance instance) {
			var thumbnail = !string.IsNullOrEmpty(instance.Thumbnail)
				? instance.Thumbnail
				: World?.BestImage(1f)?.Url;

			var title = !string.IsNullOrEmpty(instance.Title)
				? instance.Title
				: World?.Title?.Resolve() ?? instance.Identifier.ToString();

			return UiLayout.EmbedRow(
				thumbnail,
				null,
				$"@localizations/world.instance.text(\"{title}\")",
				$"@localizations/world.instance.label({instance.Name})",
				() => OpenInstance(instance)
			);
		}

		private static UiNode State(string icon, string key)
			=> Ui.Column(
				Ui.Props(("style", UiLayout.STATE_STYLE)),
				Ui.Image(icon, Ui.Props(("style", UiLayout.STATE_ICON_STYLE))),
				Ui.Text("@localizations/" + key, Ui.Props(("style", UiLayout.STATE_LABEL_STYLE)))
			);

		private void OpenInstance(IInstance instance)
			  => Context?.Tab?.Navigate(
				"instance",
				("instance", instance),
				("world", World)
			);

		private UiNode TitleNode() {
			if (World == null)
				return Ui.Text(
					StateLabel(),
					Ui.Props(
						("style", UiLayout.TITLE_STYLE),
						("size", 36),
						("align", "middle-center"),
						("width", "fill")
					)
				);

			var node = Ui.Text(
				"@localizations/world.title",
				Ui.Props(
					("style", UiLayout.TITLE_STYLE),
					("size", 36),
					("align", "middle-center"),
					("width", "fill")
				)
			);
			node.Props["args"] = new object[] { World.Title?.Resolve() };
			return node;
		}

		private UiNode IdentifierNode() {
			if (World == null)
				return Ui.Text(
					StateLabel(),
					Ui.Props(
						("style", UiLayout.CAPTION_STYLE),
						("align", "middle-center"),
						("width", "fill")
					)
				);

			var node = Ui.Text(
				"@localizations/world.identifier",
				Ui.Props(
					("style", UiLayout.CAPTION_STYLE),
					("align", "middle-center"),
					("width", "fill")
				)
			);
			node.Props["args"] = new object[] {
				World.Identifier.ToString(),
				World.Id.ToString(),
				World.Server
			};
			return node;
		}

		private UiNode HeaderTitleNode() {
			var node = Ui.Text(
				World == null ? StateLabel() : "@localizations/world.about.title",
				Ui.Props(("style", UiLayout.TITLE_STYLE))
			);

			if (World != null)
				node.Props["args"] = new object[] {
					World.Title?.Resolve() ?? World.Identifier.ToString()
				};

			return node;
		}

		private string StateLabel()
			=> _loading || (World == null && !_error)
				? "@localizations/world.loading"
				: "@localizations/world.error";

		private string Description()
			=> World?.Description?.Resolve();

		private static UiNode TextNode(string key, string style, params object[] args) {
			var node = Ui.Text(key, Ui.Props(("style", style)));

			if (args.Length > 0)
				node.Props["args"] = args;

			return node;
		}

		#endregion

		#region Actions

		private UiNode ActionsBox()
			=> Ui.Column(
				Ui.Props(
					("style", UiLayout.BOX_STYLE),
					("width", "fill"),
					("height", "auto"),
					("align", "top-left")
				),
				Ui.Text(
					"@localizations/world.about.actions",
					Ui.Props(
						("style", UiLayout.CAPTION_STYLE),
						("color", "@color/text-strong")
					)
				),
				Ui.Element(
					"grid",
					Ui.Props(
						("width", "fill"),
						("height", "auto"),
						("gap", "@dimen/gap"),
						("cell", new Vector2(150f, 100f)),
						("align", "upper-center")
					),
					new List<UiNode>(5) {
						OfflineTile(),
						UiLayout.ActionTile(
							"icons/edit_location.png",
							"@localizations/world.instance.make",
							MakeInstance,
							World == null
						),
						CacheTile(),
						FavoriteTile(),
						HomeTile()
					}
				)
			);

		private UiNode OfflineTile() {
			var pending = OfflineSession;

			if (pending != null && pending.State.Cancelable)
				return UiLayout.ActionTile(
					"icons/cancel.png",
					"@localizations/world.offline.cancel",
					JoinOffline,
					false,
					null,
					null,
					new Func<float>(() => OfflineProgress)
				);

			if (pending != null)
				return UiLayout.ActionTile(
					"icons/distance.png",
					"@localizations/world.offline.loading",
					null,
					true,
					null,
					null,
					new Func<float>(() => OfflineProgress)
				);

			return UiLayout.ActionTile(
				"icons/distance.png",
				"@localizations/world.offline.join",
				JoinOffline,
				Asset == null || World == null,
				null,
				null,
				new Func<float>(() => 0f)
			);
		}

		private UiNode CacheTile()
			=> UiLayout.ActionTile(
				"icons/cache" + CacheState + ".png",
				"@localizations/world.cache." + CacheLabel,
				OnCachePressed,
				Asset == null,
				() => SetCacheHover(true),
				() => SetCacheHover(false),
				new Func<float>(() => _cacheRunning ? _cacheProgress : 0f)
			);

		private UiNode FavoriteTile() {
			var icon = _favoriteHover
				? _isFavorite ? "icons/bookmark_remove.png" : "icons/bookmark_add.png"
				: _isFavorite ? "icons/bookmark_star.png" : "icons/bookmark.png";

			var label = _favoriteHover
				? _isFavorite ? "@localizations/world.favorite.remove" : "@localizations/world.favorite.add"
				: _isFavorite ? "@localizations/world.favorite.star" : "@localizations/world.favorite.none";

			return UiLayout.ActionTile(
				icon,
				label,
				() => FavoriteAsync().Forget(),
				_busy || World == null,
				() => SetFavoriteHover(true),
				() => SetFavoriteHover(false)
			);
		}

		private UiNode HomeTile() {
			var home = IsHome;

			var icon = _homeHover
				? home ? "icons/home_remove.png" : "icons/home_add.png"
				: home ? "icons/home_star.png" : "icons/home.png";

			var label = _homeHover
				? home ? "@localizations/world.home.remove" : "@localizations/world.home.add"
				: home ? "@localizations/world.home.star" : "@localizations/world.home.none";

			return UiLayout.ActionTile(
				icon,
				label,
				() => HomeAsync().Forget(),
				_busy || World == null,
				() => SetHomeHover(true),
				() => SetHomeHover(false)
			);
		}

		private void SetCacheHover(bool value) {
			if (_cacheHover == value)
				return;

			_cacheHover = value;
			Invalidate();
		}

		private void SetFavoriteHover(bool value) {
			if (_favoriteHover == value)
				return;

			_favoriteHover = value;
			Invalidate();
		}

		private void SetHomeHover(bool value) {
			if (_homeHover == value)
				return;

			_homeHover = value;
			Invalidate();
		}

		private void MakeInstance() {
			if (World == null)
				return;

			Context?.Tab?.Navigate(
				"instance_create",
				("world", World),
				("release", AssetIdentifierExtensions.IsPreferredVersion(Release) ? 0u : Release)
			);
		}

		private bool IsHome
			=> Main.UserAPI?.Current != null && Main.UserAPI.Current.Home.Equals(World?.Identifier);

		private async UniTaskVoid HomeAsync() {
			var world = World;
			if (world == null || _busy || Main.UserAPI?.Current == null)
				return;

			_busy = true;
			_homeHover = false;
			Invalidate();

			try {
				var hasHome = IsHome;
				await Main.UserAPI.UpdateCurrent(
					new UpdateCurrentRequest {
						Home = hasHome ? Identifier.Invalid : world.Identifier
					}
				);
			} finally {
				_busy = false;
				Invalidate();
			}
		}

		private async UniTaskVoid FavoriteAsync() {
			var world = World;
			if (world == null || _busy || Main.Instance == null)
				return;

			_busy = true;
			Invalidate();

			try {
				var favorites = _isFavorite
					? await Main.Instance.RemoveFavorite(world.Identifier)
					: await Main.Instance.AddFavorite(world.Identifier);

				_isFavorite = favorites?.Values != null
					&& Array.Exists(favorites.Values, value => value.Equals(world.Identifier));
				_favoriteKnown = true;
				_favoriteHover = false;
			} finally {
				_busy = false;
				Invalidate();
			}
		}

		#endregion

		#region Offline sessions

		private ISession OfflineSession {
			get {
				foreach (var session in Main.SessionAPI?.GetSessions() ?? Array.Empty<ISession>()) {
					if (!session.Match(_identifier))
						continue;

					if (session.State.Status == Status.Pending)
						return session;
				}

				return null;
			}
		}

		private float OfflineProgress {
			get {
				var session = OfflineSession;

				if (session == null)
					return 0f;

				var progress = session.State.Progress;
				return Mathf.Clamp01(progress < 0f ? 0f : progress);
			}
		}

		private void JoinOffline() {
			if (World == null)
				return;

			var pending = OfflineSession;

			if (pending != null) {
				if (pending.State.Cancelable)
					CloseOffline(pending).Forget();
				return;
			}

			var world = World.Identifier;
			var meta = new Dictionary<string, string[]>(world.Query);

			if (AssetIdentifierExtensions.IsPreferredVersion(Release))
				meta.Remove(AssetIdentifierExtensions.RELEASE_QUERY);
			else
				meta[AssetIdentifierExtensions.RELEASE_QUERY] = new[] { Release.ToString() };

			world = new Identifier("w", world.Id, meta, world.Server);

			Main.SessionAPI.TryMake(
				"offline",
				new Dictionary<string, object> {
					{ "world", world },
					{ "set_current", true }
				},
				out _
			);

			Invalidate();
		}

		private static async UniTaskVoid CloseOffline(ISession session) {
			var api = Main.SessionAPI;

			if (api != null && session != null)
				await api.Close(session.Id);
		}

		#endregion

		#region Cache

		private bool InCache
			=> Asset != null && Main.Instance != null && Main.Instance.HasInCache(Asset.CacheKey());

		private ICaching Download
			=> Asset != null && Main.Instance != null
				? Main.Instance.GetDownload(Asset.Url, Asset.CacheKey())
				: null;

		private bool Downloading
			=> Download is { IsRunning: true };

		private int CacheState {
			get {
				var state = ((InCache ? 1 : 0) << 2)
					| ((Downloading ? 1 : 0) << 1)
					| (_cacheHover ? 1 : 0);

				return state > 5
					? state - 4
					: state;
			}
		}

		private string CacheLabel
			=> CacheState switch {
				0 => "none",
				1 => "add",
				2 => "downloading",
				3 => "cancel",
				4 => "downloaded",
				5 => "remove",
				_ => "none"
			};

		private void OnCachePressed() {
			if (Asset == null || Main.Instance == null)
				return;

			var download = Download;

			if (download is { IsRunning: true }) {
				download.Cancel();
				Invalidate();
				return;
			}

			if (InCache) {
				Main.Instance.RemoveFromCache(Asset.CacheKey());
				Invalidate();
				return;
			}

			Main.Instance.DownloadToCache(new IdentifierCache(_identifier, Asset)).Start().Forget();
			Invalidate();
		}

		#endregion

		#region Instances

		private void RefreshInstances()
			=> RefreshInstancesAsync().Forget();

		private async UniTaskVoid RefreshInstancesAsync() {
			var world = World;
			if (world == null)
				return;

			_instancesCts?.Cancel();
			_instancesCts?.Dispose();

			var cts = new CancellationTokenSource();
			_instancesCts = cts;

			var token = ++_instancesToken;
			var api = Client.InstanceAPI;

			if (api == null) {
				_instances = Array.Empty<IInstance>();
				Invalidate();
				return;
			}

			var tasks = new List<UniTask<IInstance[]>>();

			foreach (var server in SearchHelper.ServersBy("instance")) {
				var request = new Nox.CCK.Instances.SearchRequest {
					World = world.Identifier,
					Server = server.Address
				};
				tasks.Add(SearchServer(api, request, cts.Token));
			}

			if (tasks.Count == 0) {
				_instances = Array.Empty<IInstance>();
				Invalidate();
				return;
			}

			var results = await UniTask.WhenAll(tasks);

			if (token != _instancesToken)
				return;

			_instances = results
				.SelectMany(items => items)
				.ToArray();

			Invalidate();
		}

		private static async UniTask<IInstance[]> SearchServer(
			IInstanceAPI api,
			Nox.CCK.Instances.SearchRequest request,
			CancellationToken token
		) {
			if (token.IsCancellationRequested)
				return Array.Empty<IInstance>();

			var response = await api.Search(request).AttachExternalCancellation(token);

			return response?.Items ?? Array.Empty<IInstance>();
		}

		#endregion

		#region Description

		private UiNode DescriptionBox()
			=> Ui.Column(
				Ui.Props(
					("style", UiLayout.BOX_STYLE),
					("width", "fill"),
					("height", "auto"),
					("align", "top-left")
				),
				Ui.Text(
					"@localizations/world.about.description",
					Ui.Props(
						("style", UiLayout.CAPTION_STYLE),
						("color", "@color/text-strong")
					)
				),
				Ui.Element(
					"text",
					Ui.Props(
						("markdown", Description()),
						("style", UiLayout.BODY_STYLE),
						("width", "fill"),
						("wrap", true)
					),
					(IEnumerable<UiNode>)null
				)
			);

		#endregion
	}
}
