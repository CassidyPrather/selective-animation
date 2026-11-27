using System;
using NUnit.Framework;
using Wirenook.SelectiveAnimation.Core;

namespace Wirenook.SelectiveAnimation.Tests
{
    public class LatchModelTests
    {
        private static readonly float[] FrameRates = { 20f, 45f, 72f, 90f, 144f };

        /// <summary>What the wearer does, as a function of time: where the pointer is and what is held.</summary>
        private sealed class Act
        {
            public Func<float, bool> Pointed = time => false;
            public Func<float, bool> Mark = time => false;
            public Func<float, bool> Unmark = time => false;
            public Func<float, bool> Clear = time => false;
        }

        /// <summary>Runs one viewer's latch through an act that reaches them late.</summary>
        /// <param name="poseDelay">Seconds the pointer's pose takes to arrive.</param>
        /// <param name="bitDelay">Seconds the synced bits take.</param>
        private static LatchModel Watch(LatchModel latch, Act act, float seconds, float frameRate, float poseDelay = 0f, float bitDelay = 0f)
        {
            var step = 1f / frameRate;
            for (var time = 0f; time < seconds; time += step)
                latch.Step(step, act.Pointed(time - poseDelay), act.Mark(time - bitDelay), act.Unmark(time - bitDelay), act.Clear(time - bitDelay));
            return latch;
        }

        private static Func<float, bool> Between(float from, float to) => time => time >= from && time < to;

        [Test]
        public void HoldingOnSomeoneForTheDwellSelectsThem()
        {
            var timing = new LatchTiming();
            foreach (var rate in FrameRates)
            {
                var act = new Act { Pointed = Between(0f, 10f), Mark = Between(1f, 1f + timing.Dwell + 3f / rate) };
                var latch = Watch(new LatchModel(timing), act, 0.9f, rate);
                Assert.IsFalse(latch.Selected, "before the button, at " + rate + " fps");
                Watch(latch, new Act { Pointed = act.Pointed, Mark = time => act.Mark(time + 0.9f) }, 2f, rate);
                Assert.IsTrue(latch.Selected, "after a dwell, at " + rate + " fps");
            }
        }

        [Test]
        public void StaysSelectedWhenEverythingIsLetGo()
        {
            var timing = new LatchTiming();
            var act = new Act { Pointed = Between(0f, 1f), Mark = Between(0f, 1f) };
            var latch = Watch(new LatchModel(timing), act, 30f, 72f);
            Assert.IsTrue(latch.Selected);
            Assert.AreEqual(LatchState.On, latch.State);
            Assert.AreEqual(1f, latch.Level);
        }

        [Test]
        public void APointerSweepingPastSelectsNobody()
        {
            var timing = new LatchTiming();
            foreach (var rate in FrameRates)
            {
                // Mark held the whole time; the pointer crosses this viewer in half a dwell.
                var act = new Act { Pointed = Between(1f, 1f + timing.Dwell * 0.5f), Mark = Between(0f, 10f) };
                var latch = Watch(new LatchModel(timing), act, 5f, rate);
                Assert.IsFalse(latch.Selected, rate + " fps");
                Assert.AreEqual(LatchState.Off, latch.State, "and what it gathered has drained, at " + rate + " fps");
            }
        }

        [Test]
        public void ATapOfTheButtonSelectsNobody()
        {
            var timing = new LatchTiming();
            var act = new Act { Pointed = Between(0f, 10f), Mark = Between(1f, 1f + timing.Dwell * 0.5f) };
            Assert.IsFalse(Watch(new LatchModel(timing), act, 5f, 72f).Selected);
        }

        [Test]
        public void TheWearerIsNeverSelectedByPointingAlone()
        {
            var act = new Act { Pointed = Between(0f, 10f) };
            Assert.IsFalse(Watch(new LatchModel(new LatchTiming()), act, 10f, 72f).Selected);
        }

        [Test]
        public void AFlickeringPointerStillSelects()
        {
            var timing = new LatchTiming();
            // On for 80 ms, off for 20, over and over: a ray grazing the edge of someone.
            var act = new Act { Pointed = time => time % 0.1f < 0.08f, Mark = Between(0f, 10f) };
            foreach (var rate in new[] { 72f, 90f, 144f })
                Assert.IsTrue(Watch(new LatchModel(timing), act, timing.Dwell * 2f, rate).Selected, rate + " fps");
        }

        [Test]
        public void UnmarkingIsTheSameActTheOtherWay()
        {
            var timing = new LatchTiming();
            foreach (var rate in FrameRates)
            {
                var latch = Watch(new LatchModel(timing), new Act { Pointed = Between(0f, 1f), Mark = Between(0f, 1f) }, 1.5f, rate);
                Assert.IsTrue(latch.Selected);

                // Half a dwell of unmarking takes nothing away once it has recovered.
                Watch(latch, new Act { Pointed = Between(0f, timing.Dwell * 0.5f), Unmark = Between(0f, 1f) }, 3f, rate);
                Assert.IsTrue(latch.Selected, "half a dwell, at " + rate + " fps");
                Assert.AreEqual(LatchState.On, latch.State);

                Watch(latch, new Act { Pointed = Between(0f, 1f), Unmark = Between(0f, 1f) }, 1.5f, rate);
                Assert.IsFalse(latch.Selected, "a whole dwell, at " + rate + " fps");
                Assert.AreEqual(LatchState.Off, latch.State);
            }
        }

        [Test]
        public void BothButtonsAtOnceDoNothing()
        {
            var act = new Act { Pointed = Between(0f, 10f), Mark = Between(0f, 10f), Unmark = Between(0f, 10f) };
            Assert.IsFalse(Watch(new LatchModel(new LatchTiming()), act, 5f, 72f).Selected);
        }

        [Test]
        public void ClearingEmptiesItAtOnce()
        {
            var timing = new LatchTiming();
            var latch = Watch(new LatchModel(timing), new Act { Pointed = Between(0f, 1f), Mark = Between(0f, 1f) }, 1.5f, 72f);
            Assert.IsTrue(latch.Selected);
            latch.Step(1f / 72f, false, false, false, true);
            Assert.IsFalse(latch.Selected);
            Assert.AreEqual(0f, latch.Level);
        }

        [Test]
        public void TheWearersConfirmationMeansTheViewerGotThere()
        {
            // The wearer holds "mark" on someone until their own client confirms, and lets go on
            // that frame. The pose and the bit reach the viewer by different routes; as long as
            // they arrive within the margin of each other, the viewer has been selected.
            var timing = new LatchTiming();
            foreach (var rate in FrameRates)
            {
                var step = 1f / rate;
                var confirm = new ConfirmModel(timing);
                var released = 0f;
                for (var time = 0f; !confirm.Confirmed; time += step)
                {
                    confirm.Step(step, true, true);
                    released = time + step;
                }

                Assert.GreaterOrEqual(released, timing.ConfirmAfter - 0.001f);
                var act = new Act { Pointed = Between(0f, released), Mark = Between(0f, released) };
                // A frame or two of the margin goes on the viewer's own frame boundaries.
                var apart = timing.ConfirmMargin - 3f * step;
                foreach (var (pose, bit) in new[] { (0.1f, 0.1f), (0.1f, 0.1f + apart), (0.1f + apart, 0.1f), (0.4f, 0.4f) })
                {
                    if (apart < 0f) continue;
                    var latch = Watch(new LatchModel(timing), act, released + 2f, rate, pose, bit);
                    Assert.IsTrue(latch.Selected, "pose " + pose + " s late, bit " + bit + " s late, at " + rate + " fps");
                }
            }
        }

        [Test]
        public void TheConfirmationStartsAgainAtAnyBreak()
        {
            var timing = new LatchTiming();
            var confirm = new ConfirmModel(timing);
            const float step = 1f / 72f;
            for (var time = 0f; time < timing.ConfirmAfter * 0.8f; time += step) confirm.Step(step, true, true);
            confirm.Step(step, false, true);
            for (var time = 0f; time < timing.ConfirmAfter * 0.8f; time += step) confirm.Step(step, true, true);
            Assert.IsFalse(confirm.Confirmed);
            for (var time = 0f; time < timing.ConfirmAfter * 0.3f; time += step) confirm.Step(step, true, true);
            Assert.IsTrue(confirm.Confirmed);
            confirm.Step(step, true, false);
            Assert.IsFalse(confirm.Confirmed);
        }

        [Test]
        public void RefusesTimingsThatUndoThePoint()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new LatchTiming(dwell: 0.01f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new LatchTiming(dwell: 0.5f, forgive: 0.2f));
            Assert.Throws<ArgumentOutOfRangeException>(() => new LatchTiming(confirmMargin: -0.1f));
        }
    }

    public class NamesTests
    {
        [Test]
        public void KeepsVrlabsNameForSelected()
        {
            Assert.AreEqual("SelectiveAnimation/IsSelected", new SelectorNames().IsSelected);
        }

        [Test]
        public void ASecondSelectorSharesNothing()
        {
            var first = new SelectorNames();
            var second = new SelectorNames("Other/");
            Assert.AreEqual("Other/Selected", second.Selected);
            Assert.AreNotEqual(first.Mark, second.Mark);
            Assert.AreEqual("Other/Me_Hit", second.MeHit);
            Assert.AreEqual("Other/Sight_Ratio", second.SightRatio);
        }

        [Test]
        public void ACircleIsFoundByItsName()
        {
            Assert.AreEqual("Wirenook/Circle/Staff", CircleNames.Tag("Staff"));
            Assert.AreEqual("Circle/Staff/Seen", CircleNames.Seen("Staff"));
            Assert.AreNotEqual(CircleNames.Tag("Staff"), CircleNames.Tag("Ghosts"));
        }

        [Test]
        public void RefusesNamesThatWouldBreakAPath()
        {
            foreach (var name in new[] { "", " ", "a/b", " Staff", "Staff ", new string('x', CircleNames.MaxLength + 1), "tag,other" })
                Assert.Throws<ArgumentException>(() => CircleNames.Tag(name), "\"" + name + "\"");
            Assert.DoesNotThrow(() => CircleNames.Tag("Night Shift_2-b"));
        }
    }
}
