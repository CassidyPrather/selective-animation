using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Wirenook.SelectiveAnimation.Core;

namespace Wirenook.SelectiveAnimation.Tests
{
    public class AudienceTests
    {
        private static readonly Audience Circle = Audience.WhenTrue("Circle/Staff/Seen");
        private static readonly Audience Selected = Audience.WhenAbove("SelectiveAnimation/Selected");
        private static readonly Audience Open = Audience.WhenEqual("Mode", 0);
        private static readonly Audience Targeted = Audience.WhenEqual("Mode", 4);

        /// <summary>Every combination of what a viewer's client could hold.</summary>
        private static IEnumerable<Dictionary<string, float>> Viewers()
        {
            foreach (var local in new[] { 0f, 1f })
                foreach (var seen in new[] { 0f, 1f })
                    foreach (var selected in new[] { 0f, 1f })
                        foreach (var mode in new[] { 0f, 1f, 4f })
                        {
                            yield return new Dictionary<string, float>
                            {
                                { "IsLocal", local },
                                { "Circle/Staff/Seen", seen },
                                { "SelectiveAnimation/Selected", selected },
                                { "Mode", mode },
                            };
                        }
        }

        private static void SameAs(Audience audience, Func<Dictionary<string, float>, bool> expected)
        {
            foreach (var viewer in Viewers())
            {
                var described = string.Join(", ", viewer.Select(pair => pair.Key + "=" + pair.Value));
                Assert.AreEqual(expected(viewer), audience.Includes(name => viewer[name]), audience + " for " + described);
            }
        }

        [Test]
        public void EveryoneAndNobodyAreEachOthersOpposite()
        {
            Assert.IsTrue(Audience.Everyone.IsEveryone);
            Assert.IsTrue(Audience.Nobody.IsNobody);
            Assert.IsTrue(Audience.Everyone.Not().IsNobody);
            Assert.IsTrue(Audience.Nobody.Not().IsEveryone);
            SameAs(Audience.Everyone, viewer => true);
            SameAs(Audience.Nobody, viewer => false);
        }

        [Test]
        public void CombinesAsTheWordsSay()
        {
            // What a game master's "seen by the circle, or by whoever I chose while that mode is on" comes to.
            var visible = Open.Or(Circle).Or(Audience.Wearer).Or(Targeted.And(Selected));
            SameAs(visible, viewer =>
                viewer["Mode"] == 0f || viewer["Circle/Staff/Seen"] == 1f || viewer["IsLocal"] == 1f ||
                viewer["Mode"] == 4f && viewer["SelectiveAnimation/Selected"] == 1f);
            SameAs(Circle & Selected, viewer => viewer["Circle/Staff/Seen"] == 1f && viewer["SelectiveAnimation/Selected"] == 1f);
            SameAs(Circle | Selected, viewer => viewer["Circle/Staff/Seen"] == 1f || viewer["SelectiveAnimation/Selected"] == 1f);
        }

        [Test]
        public void NotIsExactlyTheRest()
        {
            var audiences = new[]
            {
                Circle, Selected, Open, Audience.Wearer, Audience.Others,
                Circle.Or(Selected), Circle.And(Selected),
                Open.Or(Circle).Or(Audience.Wearer).Or(Targeted.And(Selected)),
                Circle.And(Audience.Others).Or(Targeted.And(Selected).And(Audience.WhenFalse("IsLocal"))),
            };
            foreach (var audience in audiences)
            {
                var rest = audience.Not();
                SameAs(rest, viewer => !audience.Includes(name => viewer[name]));
                SameAs(rest.Not(), viewer => audience.Includes(name => viewer[name]));
            }
        }

        [Test]
        public void DropsWhatCannotHappen()
        {
            Assert.IsTrue(Circle.And(Circle.Not()).IsNobody);
            Assert.IsTrue(Open.And(Targeted).IsNobody);
            Assert.IsTrue(Open.And(Audience.WhenNotEqual("Mode", 0)).IsNobody);
            Assert.IsTrue(Audience.WhenAbove("Level", 0.8f).And(Audience.WhenBelow("Level", 0.2f)).IsNobody);
            Assert.IsFalse(Audience.WhenAbove("Level", 0.2f).And(Audience.WhenBelow("Level", 0.8f)).IsNobody);
        }

        [Test]
        public void DropsWhatSaysNothingNew()
        {
            Assert.AreEqual(1, Circle.Or(Circle).Ways.Count);
            Assert.AreEqual(1, Circle.And(Circle).Ways[0].Count);
            // "The circle" already covers "the circle, selected".
            var absorbed = Circle.Or(Circle.And(Selected));
            Assert.AreEqual(1, absorbed.Ways.Count);
            Assert.AreEqual(1, absorbed.Ways[0].Count);
            Assert.IsTrue(Circle.Or(Audience.Everyone).IsEveryone);
            Assert.AreEqual(Circle.ToString(), Circle.And(Audience.Everyone).ToString());
        }

        [Test]
        public void RefusesOneParameterTestedAsTwoKinds()
        {
            Assert.Throws<InvalidOperationException>(() => Audience.WhenTrue("Mode").And(Open));
            Assert.Throws<InvalidOperationException>(() => Audience.WhenAbove("Mode").And(Open));
        }

        [Test]
        public void ListsItsFactsOnce()
        {
            var audience = Open.Or(Circle).Or(Targeted.And(Selected)).Or(Circle.And(Selected));
            CollectionAssert.AreEquivalent(
                new[] { "Mode == 0", "Circle/Staff/Seen", "Mode == 4", "SelectiveAnimation/Selected > 0.5" },
                audience.Facts.Select(fact => fact.ToString()).ToArray());
        }
    }
}
