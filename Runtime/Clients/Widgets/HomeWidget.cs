using System;
using Cysharp.Threading.Tasks;
using Nox.CCK.Convertors;
using Nox.CCK.Language;
using Nox.CCK.Network;
using Nox.CCK.Network.Assets;
using Nox.CCK.Utils;
using Nox.UI.Declarative;
using Nox.UI.Declarative.Layouts;
using Nox.UI.Widgets;
using Nox.Users;
using UnityEngine;

namespace Nox.Worlds.Runtime.Clients.Widgets {
	public class HomeWidget : IWidgetDocument {
		public static string GetDefaultPath()
			=> "home";

		public static IWidgetGenerator Generator()
			=> new WidgetGenerator(
				context => GetHome().IsValid()
					? new HomeWidget(context)
					: null
			);

		private readonly IContext _context;

		private UiNode _root;
		private bool _loaded;
		private string _title;
		private string _banner;

		public HomeWidget(IContext context)
			=> _context = context;

		public string Path
			=> GetDefaultPath();

		public Vector2Int Size
			=> new(3, 2);

		public int Priority
			=> 99;

		public INode Root {
			get {
				if (_root != null && !_root.IsDirty)
					return _root;

				_root = Build();
				Load();

				return _root;
			}
		}

		static internal Identifier GetHome(ICurrentUser current = null) {
			var user = current ?? Main.UserAPI?.Current;
			return user != null
				? user.Home
				: Identifier.Invalid;
		}

		private UiNode Build()
			=> UiWidgetCard.Tile(
				UiWidgetCard.Cover(_banner),
				string.IsNullOrEmpty(_title)
					? new Language("world.no_home")
					: Language.Literal(_title),
				OnClick,
				icon: "icons/home.png"
			);

		private void Load() {
			if (_loaded)
				return;

			_loaded = true;
			Fetch().Forget();
		}

		private async UniTask Fetch() {
			var identifier = GetHome();

			if (!identifier.IsValid())
				return;

			var home = await Main.Instance.Network.Fetch(identifier);

			if (home == null)
				return;

			_title = home.Title?.Resolve() ?? identifier.ToString();
			_banner = home.BestImage(16f / 9f)?.Url;

			if (_root != null)
				_root.IsDirty = true;
		}

		private void OnClick()
			=> _context?.Tab?.Navigate(
				WorldPage.GetStaticKey(),
				("identifier", GetHome())
			);
	}
}
