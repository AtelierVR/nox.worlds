using System;
using System.Collections.Generic;
using Nox.CCK.Network;

namespace Nox.CCK.Worlds {
	public readonly struct Categories : IEquatable<Categories> {
		public const string PREFIX = "category_";

		public string Name { get; }
		public string Display { get; }

		private Categories(string name, string display) {
			Name    = name;
			Display = display ?? name;
		}

		public static Categories None     => new("none",     "None");
		public static Categories Cinema   => new("cinema",   "Cinema");
		public static Categories Concert  => new("concert",  "Concert");
		public static Categories Game     => new("game",     "Game");
		public static Categories Chill    => new("chill",    "Chill");
		public static Categories Creative => new("creative", "Creative");
		public static Categories Roleplay => new("roleplay", "Roleplay");
		public static Categories Event    => new("event",    "Event");

		public string TagName
			=> PREFIX + Name;

		public static Categories From(string name, string display = null)
			=> new(name, display);

		public static Categories FromName(string name) {
			if (string.IsNullOrEmpty(name))
				return None;

			var value = name.Trim().ToLowerInvariant();
			if (value.StartsWith(PREFIX, StringComparison.Ordinal))
				value = value.Substring(PREFIX.Length);

			if (value == Cinema.Name)
				return Cinema;
			if (value == Concert.Name)
				return Concert;
			if (value == Game.Name)
				return Game;
			if (value == Chill.Name)
				return Chill;
			if (value == Creative.Name)
				return Creative;
			if (value == Roleplay.Name)
				return Roleplay;
			if (value == Event.Name)
				return Event;

			return None;
		}

		public static Categories From(Tag tag)
			=> tag.Value != null && tag.Value.StartsWith(PREFIX, StringComparison.Ordinal)
				? FromName(tag.Value)
				: None;

		public static Categories From(IEnumerable<string> tags) {
			if (tags == null)
				return None;

			foreach (var raw in tags) {
				if (!Tag.TryParse(raw, out var tag))
					continue;

				var category = From(tag);
				if (category != None)
					return category;
			}

			return None;
		}

		public bool Equals(Categories other)
			=> string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);

		public override bool Equals(object obj)
			=> obj is Categories other && Equals(other);

		public override int GetHashCode()
			=> Name?.ToLowerInvariant().GetHashCode() ?? 0;

		public override string ToString()
			=> Name;

		public static bool operator ==(Categories a, Categories b)
			=> a.Equals(b);

		public static bool operator !=(Categories a, Categories b)
			=> !a.Equals(b);
	}
}
