using System;

namespace Wirenook.SelectiveAnimation.Core
{
    /// <summary>
    /// The animator parameters of one selector, under one prefix. A second
    /// selector on the same avatar takes another prefix and shares nothing
    /// with the first.
    ///
    /// Four of them are synced (a bit each): <see cref="Aim"/>,
    /// <see cref="Mark"/>, <see cref="Unmark"/> and <see cref="Clear"/>.
    /// Everything else is worked out by each viewer's client for itself,
    /// which is the whole point: what a viewer's copy of the avatar holds in
    /// <see cref="Selected"/> is about that viewer and nobody else.
    /// </summary>
    public sealed class SelectorNames
    {
        /// <summary>The prefix VRLabs' Selective Animation uses, kept so that an animator written for theirs reads ours.</summary>
        public const string DefaultPrefix = "SelectiveAnimation";

        public string Prefix { get; }

        public SelectorNames(string prefix = DefaultPrefix)
        {
            if (string.IsNullOrWhiteSpace(prefix)) throw new ArgumentException("A selector needs a parameter prefix.", nameof(prefix));
            Prefix = prefix.TrimEnd('/');
        }

        private string Named(string name) => Prefix + "/" + name;

        /// <summary>Synced bool: the wearer is aiming. The rays are cast only while it is on.</summary>
        public string Aim => Named("Aim");

        /// <summary>Synced bool, held: whoever the pointer rests on is being marked.</summary>
        public string Mark => Named("Mark");

        /// <summary>Synced bool, held: whoever the pointer rests on is being unmarked.</summary>
        public string Unmark => Named("Unmark");

        /// <summary>Synced bool, a pulse the wearer's client times: everyone is unmarked.</summary>
        public string Clear => Named("Clear");

        /// <summary>The wearer's own: the menu's "clear" button, which their client turns into the pulse.</summary>
        public string ClearAsk => Named("ClearAsk");

        /// <summary>The wearer's own, saved: fists are buttons while aiming.</summary>
        public string Hands => Named("Hands");

        /// <summary>Prefix of the ray that only the local viewer's own body stops (<c>_Hit</c>, <c>_Ratio</c>).</summary>
        public string Me => Named("Me");

        /// <summary>Prefix of the ray that the world and other people stop: the reticle for the wearer, and for a viewer what stands in the way.</summary>
        public string Sight => Named("Sight");

        public string MeHit => Me + "_Hit";
        public string MeRatio => Me + "_Ratio";
        public string SightHit => Sight + "_Hit";
        public string SightRatio => Sight + "_Ratio";

        /// <summary>The wearer's own bool: someone's body is at the reticle.</summary>
        public string OnPerson => Named("OnPerson");

        /// <summary>
        /// Float, each client's own: how much nearer the viewer's body is
        /// than whatever else the ray meets, as a share of the ray's reach.
        /// Below nought, something stands between.
        /// </summary>
        public string Gap => Named("Gap");

        /// <summary>Float, 0 or 1, each client's own: the pointer is on this viewer now.</summary>
        public string Pointed => Named("Pointed");

        /// <summary>Float, 0 to 1, each client's own: how far this viewer is towards being marked (or, once marked, from being unmarked).</summary>
        public string Level => Named("Level");

        /// <summary>Float, 0 or 1, each client's own: this viewer is selected. The one to build on.</summary>
        public string Selected => Named("Selected");

        /// <summary>
        /// Bool, each client's own, set by a parameter driver from
        /// <see cref="Selected"/>: VRLabs' name for the same thing.
        /// </summary>
        public string IsSelected => Named("IsSelected");

        /// <summary>Float: the pace the level is filling at, in levels a second; below nought, draining.</summary>
        public string Fill => Named("Fill");

        /// <summary>Float: the pace a selected viewer's level is being taken down at; below nought, it is recovering.</summary>
        public string Drain => Named("Drain");

        /// <summary>A float that is always 1, for weighting direct blend trees.</summary>
        public string One => Named("One");
    }

    /// <summary>
    /// The names a circle goes by. Two avatars are in the same circle when
    /// they were built with the same name; the tag is what their contacts
    /// find each other by.
    /// </summary>
    public static class CircleNames
    {
        public const int MaxLength = 40;

        /// <summary>The collision tag the circle's contacts carry.</summary>
        public static string Tag(string circle) => "Wirenook/Circle/" + Checked(circle);

        /// <summary>
        /// Bool, each client's own: the person looking at this avatar carries
        /// the same circle. Never true on the wearer's own client; see
        /// <see cref="Audience"/> for "members, the wearer included".
        /// </summary>
        public static string Seen(string circle) => "Circle/" + Checked(circle) + "/Seen";

        /// <summary>
        /// A circle's name is part of a parameter path and of a contact tag,
        /// so it is kept to letters, digits, spaces, dashes and underscores.
        /// </summary>
        public static string Checked(string circle)
        {
            if (string.IsNullOrWhiteSpace(circle)) throw new ArgumentException("A circle needs a name.", nameof(circle));
            if (circle.Length > MaxLength)
                throw new ArgumentException("A circle's name is at most " + MaxLength + " characters: \"" + circle + "\".", nameof(circle));
            foreach (var character in circle)
            {
                if (char.IsLetterOrDigit(character) || character == ' ' || character == '-' || character == '_') continue;
                throw new ArgumentException(
                    "A circle's name is letters, digits, spaces, dashes and underscores only: \"" + circle + "\".", nameof(circle));
            }

            if (circle != circle.Trim()) throw new ArgumentException("A circle's name has no space at either end: \"" + circle + "\".", nameof(circle));
            return circle;
        }
    }
}
