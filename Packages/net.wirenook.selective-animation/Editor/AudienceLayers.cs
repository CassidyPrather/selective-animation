using System;
using UnityEngine;
using Wirenook.Assets.Editor;
using Wirenook.SelectiveAnimation.Core;

namespace Wirenook.SelectiveAnimation.Editor
{
    /// <summary>
    /// Turns an <see cref="Audience"/> into animator transitions and layers.
    ///
    /// This is how another feature builds on the package: say who something
    /// is for, and get a layer that plays one motion on the clients of the
    /// people it is for and another on everyone else's. The layer runs on
    /// every client; what differs from one client to the next is only what
    /// the parameters hold there.
    /// </summary>
    public static class AudienceLayers
    {
        /// <summary>
        /// Declares every parameter the audience tests on the controller,
        /// each as the kind its tests need. A parameter the controller
        /// already has is left as it is.
        /// </summary>
        public static ControllerBuilder Declare(this ControllerBuilder fx, Audience audience)
        {
            foreach (var fact in audience.Facts)
            {
                if (fact.IsBool) fx.Bool(fact.Parameter);
                else if (fact.IsInt) fx.Int(fact.Parameter);
                else fx.Float(fact.Parameter);
            }

            return fx;
        }

        /// <summary>
        /// Makes a transition fire for an audience. Call it first on the
        /// transition: each way of belonging becomes an alternative, and
        /// conditions added before it would be on the first one only. To
        /// add a condition to every alternative, add it to the audience
        /// (<see cref="Audience.And"/>).
        /// </summary>
        public static TransitionBuilder For(this TransitionBuilder transition, Audience audience)
        {
            if (audience.IsNobody)
                throw new InvalidOperationException("A transition for nobody never fires; leave it out.");
            if (audience.IsEveryone)
                throw new InvalidOperationException("A transition for everyone has no condition; give it a time to wait for instead.");

            for (var way = 0; way < audience.Ways.Count; way++)
            {
                if (way > 0) transition.Or();
                foreach (var fact in audience.Ways[way])
                {
                    switch (fact.Test)
                    {
                        case FactTest.IsTrue: transition.IfTrue(fact.Parameter); break;
                        case FactTest.IsFalse: transition.IfFalse(fact.Parameter); break;
                        case FactTest.Above: transition.Greater(fact.Parameter, fact.Value); break;
                        case FactTest.Below: transition.Less(fact.Parameter, fact.Value); break;
                        case FactTest.Equal: transition.Equal(fact.Parameter, Mathf.RoundToInt(fact.Value)); break;
                        default: transition.NotEqual(fact.Parameter, Mathf.RoundToInt(fact.Value)); break;
                    }
                }
            }

            return transition;
        }

        /// <summary>The two states of a layer made by <see cref="Layer"/>; one of them is null when the audience is everyone or nobody.</summary>
        public sealed class States
        {
            /// <summary>Plays on the clients of the audience.</summary>
            public StateBuilder For;

            /// <summary>Plays on everyone else's. The layer's default, so it is also what a viewer sees on the first frame.</summary>
            public StateBuilder Rest;
        }

        /// <summary>
        /// Adds a layer that plays <paramref name="forThem"/> on the clients
        /// of the audience and <paramref name="forTheRest"/> on the others.
        /// </summary>
        /// <param name="fade">Seconds to blend from one to the other.</param>
        public static States Layer(this Audience audience, ControllerBuilder fx, string name,
            Motion forThem, Motion forTheRest, float fade = 0f)
        {
            fx.Declare(audience);
            var layer = fx.Layer(name);
            var states = new States();
            if (!audience.IsEveryone) states.Rest = layer.State("Rest", forTheRest);
            if (!audience.IsNobody) states.For = layer.State("For", forThem);
            if (states.For == null || states.Rest == null) return states;

            states.Rest.To(states.For).Fade(fade).For(audience);
            states.For.To(states.Rest).Fade(fade).For(audience.Not());
            return states;
        }
    }
}
