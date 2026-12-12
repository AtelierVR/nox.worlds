using Cysharp.Threading.Tasks;
using Nox.CCK.Convertors;
using Nox.CCK.Network.Assets;
using Nox.CCK.Sources;
using Nox.Search;
using Nox.Worlds.Runtime.Clients;

namespace Nox.Worlds.Runtime.Search {
	public class SearchData : IResultData {
		public Network.WorldAsset Reference;

		public int Id
			=> Reference.Identifier.GetHashCode();

		public string[] TitleArguments
			=> new[] { Reference.Title?.Resolve() ?? Reference.Identifier.ToString() };

		public UniTask<ImageSource> Image
			=> UniTask.FromResult(ImageSource.FromUrl(Reference.BestImage(1f)?.Url));   // square result slot

		public void OnClick(int menuId)
			=> Client.UiAPI?.Navigate(menuId, WorldPage.GetStaticKey(), ("world", Reference));
	}
}