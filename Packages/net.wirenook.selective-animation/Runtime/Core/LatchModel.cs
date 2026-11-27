using System;

namespace Wirenook.SelectiveAnimation.Core
{
    /// <summary>
    /// How long things take in the latch, and the thresholds its animator
    /// uses. The generator builds the layers from these numbers and
    /// <see cref="LatchModel"/> steps through the same rules without an
    /// animator, so the tests and the editor's check hold the two to each
    /// other.
    /// </summary>
    public sealed class LatchTiming
    {
        /// <summary>How near an end of its range the level has to be to count as there.</summary>
        public const float Edge = 0.02f;

        /// <summary>A pace slower than this, either way, counts as standing still.</summary>
        public const float Still = 0.01f;

        /// <summary>
        /// Seconds the pointer has to rest on a viewer, with "mark" held,
        /// before their client selects them. Long enough that a pointer
        /// sweeping across a room marks nobody on the way.
        /// </summary>
        public float Dwell { get; }

        /// <summary>
        /// Seconds a full level takes to drain once the pointer is lost. A
        /// level drains more slowly than it fills, so a pointer that
        /// flickers off someone for a frame or two costs them little.
        /// </summary>
        public float Forgive { get; }

        /// <summary>
        /// Seconds the wearer's own confirmation waits beyond the dwell. The
        /// pointer's pose and the "mark" bit reach a viewer by different
        /// routes; this is how far apart they may arrive and still overlap
        /// for a whole dwell.
        /// </summary>
        public float ConfirmMargin { get; }

        public LatchTiming(float dwell = 0.3f, float forgive = 0.6f, float confirmMargin = 0.25f)
        {
            if (dwell < 0.05f) throw new ArgumentOutOfRangeException(nameof(dwell), "A dwell under a twentieth of a second is a few frames: no dwell at all.");
            if (forgive < dwell) throw new ArgumentOutOfRangeException(nameof(forgive), "A level has to drain no faster than it fills.");
            if (confirmMargin < 0f) throw new ArgumentOutOfRangeException(nameof(confirmMargin));
            Dwell = dwell;
            Forgive = forgive;
            ConfirmMargin = confirmMargin;
        }

        /// <summary>Levels a second while the pointer rests on the viewer and the wearer holds the button.</summary>
        public float FillRate => 1f / Dwell;

        /// <summary>Levels a second lost while they do not.</summary>
        public float DecayRate => 1f / Forgive;

        /// <summary>Seconds the wearer holds the button on someone before their own client says "done".</summary>
        public float ConfirmAfter => Dwell + ConfirmMargin;
    }

    public enum LatchState
    {
        /// <summary>Not selected.</summary>
        Off,

        /// <summary>Not selected yet: the level is on its way up, or falling back.</summary>
        Filling,

        /// <summary>Selected.</summary>
        On,

        /// <summary>Still selected: the level is on its way down, or recovering.</summary>
        Draining,
    }

    /// <summary>
    /// One viewer's latch, as their client runs it: the same four states and
    /// the same thresholds as the generated animator layer, stepped by hand.
    ///
    /// A viewer is selected when the pointer has rested on them, with "mark"
    /// held, for a dwell; partial progress drains away rather than being
    /// kept. Unmarking is the mirror image. Clearing empties it at once.
    /// </summary>
    public sealed class LatchModel
    {
        private readonly LatchTiming _timing;

        public LatchState State { get; private set; }

        /// <summary>0 when nothing has happened, 1 when selected; in between while marking or unmarking is under way.</summary>
        public float Level { get; private set; }

        public bool Selected => State == LatchState.On || State == LatchState.Draining;

        public LatchModel(LatchTiming timing)
        {
            _timing = timing ?? throw new ArgumentNullException(nameof(timing));
        }

        /// <summary>One frame on one viewer's client.</summary>
        /// <param name="pointed">The pointer is on this viewer, as their client sees it.</param>
        /// <param name="mark">The wearer's "mark" bit, as it has reached this client.</param>
        /// <param name="unmark">Likewise "unmark".</param>
        /// <param name="clear">Likewise the "clear" pulse.</param>
        public void Step(float seconds, bool pointed, bool mark, bool unmark, bool clear)
        {
            if (clear)
            {
                State = LatchState.Off;
                Level = 0f;
                return;
            }

            // Both buttons at once ask for nothing.
            var fill = pointed && mark && !unmark ? _timing.FillRate : -_timing.DecayRate;
            var drain = pointed && unmark && !mark ? _timing.FillRate : -_timing.DecayRate;

            switch (State)
            {
                case LatchState.Off:
                    Level = 0f;
                    if (fill > LatchTiming.Still) State = LatchState.Filling;
                    break;
                case LatchState.Filling:
                    Level = Clamp(Level + fill * seconds);
                    if (Level > 1f - LatchTiming.Edge)
                    {
                        State = LatchState.On;
                        Level = 1f;
                    }
                    else if (Level < LatchTiming.Edge && fill < -LatchTiming.Still)
                    {
                        State = LatchState.Off;
                        Level = 0f;
                    }

                    break;
                case LatchState.On:
                    Level = 1f;
                    if (drain > LatchTiming.Still) State = LatchState.Draining;
                    break;
                case LatchState.Draining:
                    Level = Clamp(Level - drain * seconds);
                    if (Level < LatchTiming.Edge)
                    {
                        State = LatchState.Off;
                        Level = 0f;
                    }
                    else if (Level > 1f - LatchTiming.Edge && drain < -LatchTiming.Still)
                    {
                        State = LatchState.On;
                        Level = 1f;
                    }

                    break;
            }
        }

        private static float Clamp(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
    }

    /// <summary>
    /// The wearer's side of the same act: their own client cannot know what
    /// anyone else's has decided, so it tells them "done" once they have
    /// held the button on someone, without a break, for long enough that the
    /// other client must have got there. It starts again from nothing at any
    /// break, where a viewer's latch only drains: the confirmation is the
    /// harder of the two to get, so having it means more.
    /// </summary>
    public sealed class ConfirmModel
    {
        private readonly LatchTiming _timing;
        private float _held;

        public bool Confirmed { get; private set; }

        public ConfirmModel(LatchTiming timing)
        {
            _timing = timing ?? throw new ArgumentNullException(nameof(timing));
        }

        /// <param name="onPerson">The wearer's reticle is on someone.</param>
        /// <param name="asking">The wearer is holding "mark" or "unmark".</param>
        public void Step(float seconds, bool onPerson, bool asking)
        {
            if (!onPerson || !asking)
            {
                _held = 0f;
                Confirmed = false;
                return;
            }

            _held += seconds;
            if (_held >= _timing.ConfirmAfter) Confirmed = true;
        }
    }
}
