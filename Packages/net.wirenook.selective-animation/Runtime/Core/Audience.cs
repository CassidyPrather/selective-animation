using System;
using System.Collections.Generic;
using System.Linq;

namespace Wirenook.SelectiveAnimation.Core
{
    /// <summary>What a fact asks of its parameter. The first two are for bools, the next two for floats, the last two for integers.</summary>
    public enum FactTest
    {
        IsTrue,
        IsFalse,
        Above,
        Below,
        Equal,
        NotEqual,
    }

    /// <summary>One animator parameter passing one test: a single transition condition.</summary>
    public readonly struct Fact : IEquatable<Fact>
    {
        public string Parameter { get; }
        public FactTest Test { get; }

        /// <summary>The threshold for a float, the number for an integer; unused for a bool.</summary>
        public float Value { get; }

        public Fact(string parameter, FactTest test, float value = 0f)
        {
            if (string.IsNullOrEmpty(parameter)) throw new ArgumentException("A fact needs a parameter.", nameof(parameter));
            Parameter = parameter;
            Test = test;
            Value = test == FactTest.IsTrue || test == FactTest.IsFalse ? 0f : value;
        }

        public bool IsBool => Test == FactTest.IsTrue || Test == FactTest.IsFalse;
        public bool IsFloat => Test == FactTest.Above || Test == FactTest.Below;
        public bool IsInt => Test == FactTest.Equal || Test == FactTest.NotEqual;

        /// <summary>
        /// The fact that holds exactly when this one does not. For a float
        /// that leaves out the threshold itself, which neither "above" nor
        /// "below" includes: an animator has no other comparison. Keep
        /// thresholds off the values a parameter rests at.
        /// </summary>
        public Fact Opposite()
        {
            switch (Test)
            {
                case FactTest.IsTrue: return new Fact(Parameter, FactTest.IsFalse);
                case FactTest.IsFalse: return new Fact(Parameter, FactTest.IsTrue);
                case FactTest.Above: return new Fact(Parameter, FactTest.Below, Value);
                case FactTest.Below: return new Fact(Parameter, FactTest.Above, Value);
                case FactTest.Equal: return new Fact(Parameter, FactTest.NotEqual, Value);
                default: return new Fact(Parameter, FactTest.Equal, Value);
            }
        }

        /// <summary>Whether the fact holds for a parameter with this value (a bool as 0 or 1).</summary>
        public bool Holds(float value)
        {
            switch (Test)
            {
                case FactTest.IsTrue: return value != 0f;
                case FactTest.IsFalse: return value == 0f;
                case FactTest.Above: return value > Value;
                case FactTest.Below: return value < Value;
                case FactTest.Equal: return (int)Math.Round(value) == (int)Math.Round(Value);
                default: return (int)Math.Round(value) != (int)Math.Round(Value);
            }
        }

        /// <summary>Two facts about one parameter that can never both hold.</summary>
        public static bool Exclude(Fact a, Fact b)
        {
            if (a.Parameter != b.Parameter) return false;
            if (a.IsBool != b.IsBool || a.IsFloat != b.IsFloat)
                throw new InvalidOperationException("\"" + a.Parameter + "\" is tested as two different kinds of parameter.");

            if (a.IsBool) return a.Test != b.Test;
            if (a.IsInt)
            {
                var same = (int)Math.Round(a.Value) == (int)Math.Round(b.Value);
                if (a.Test == FactTest.Equal && b.Test == FactTest.Equal) return !same;
                return a.Test != b.Test && same;
            }

            if (a.Test == b.Test) return false;
            var above = a.Test == FactTest.Above ? a : b;
            var below = a.Test == FactTest.Above ? b : a;
            return below.Value <= above.Value;
        }

        public bool Equals(Fact other) => Parameter == other.Parameter && Test == other.Test && Value.Equals(other.Value);
        public override bool Equals(object other) => other is Fact fact && Equals(fact);
        public override int GetHashCode() => (Parameter ?? "").GetHashCode() * 31 + (int)Test * 7 + Value.GetHashCode();

        public override string ToString()
        {
            switch (Test)
            {
                case FactTest.IsTrue: return Parameter;
                case FactTest.IsFalse: return "!" + Parameter;
                case FactTest.Above: return Parameter + " > " + Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case FactTest.Below: return Parameter + " < " + Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                case FactTest.Equal: return Parameter + " == " + (int)Math.Round(Value);
                default: return Parameter + " != " + (int)Math.Round(Value);
            }
        }
    }

    /// <summary>
    /// Who something is for, as each viewer's client can tell: a condition
    /// on the animator parameters of that viewer's own copy of the avatar.
    ///
    /// It is held as a list of ways to belong, each a list of facts that all
    /// have to hold, which is exactly what an animator transition can test
    /// (alternative transitions, each with conditions). Audiences combine
    /// with <see cref="Or"/>, <see cref="And"/> and <see cref="Not"/>, so a
    /// feature can say "the circle, or anyone I have selected while the mode
    /// is 4" once and get both that transition and its opposite.
    /// </summary>
    public sealed class Audience
    {
        private readonly Fact[][] _ways;

        /// <summary>Every way of belonging. None at all is nobody; a way with no facts is everybody.</summary>
        public IReadOnlyList<IReadOnlyList<Fact>> Ways => _ways;

        private Audience(IEnumerable<IEnumerable<Fact>> ways)
        {
            _ways = Tidy(ways);
        }

        public static Audience Everyone { get; } = new Audience(new[] { new Fact[0] });
        public static Audience Nobody { get; } = new Audience(new Fact[0][]);

        public bool IsEveryone => _ways.Length == 1 && _ways[0].Length == 0;
        public bool IsNobody => _ways.Length == 0;

        public static Audience Of(Fact fact) => new Audience(new[] { new[] { fact } });

        /// <summary>Viewers on whose client a bool parameter is on.</summary>
        public static Audience WhenTrue(string parameter) => Of(new Fact(parameter, FactTest.IsTrue));

        public static Audience WhenFalse(string parameter) => Of(new Fact(parameter, FactTest.IsFalse));

        /// <summary>Viewers on whose client a float parameter is above a threshold; a half, for one that rests at 0 or 1.</summary>
        public static Audience WhenAbove(string parameter, float threshold = 0.5f) => Of(new Fact(parameter, FactTest.Above, threshold));

        public static Audience WhenBelow(string parameter, float threshold = 0.5f) => Of(new Fact(parameter, FactTest.Below, threshold));

        /// <summary>Everyone, while an integer parameter has this value: for a synced mode.</summary>
        public static Audience WhenEqual(string parameter, int value) => Of(new Fact(parameter, FactTest.Equal, value));

        public static Audience WhenNotEqual(string parameter, int value) => Of(new Fact(parameter, FactTest.NotEqual, value));

        /// <summary>The wearer themselves: VRChat's <c>IsLocal</c>.</summary>
        public static Audience Wearer => WhenTrue("IsLocal");

        /// <summary>Everyone but the wearer.</summary>
        public static Audience Others => WhenFalse("IsLocal");

        /// <summary>The wearer's friends: VRChat's <c>IsOnFriendsList</c>, which is false on the wearer's own client.</summary>
        public static Audience Friends => WhenTrue("IsOnFriendsList");

        public Audience Or(Audience other) => new Audience(_ways.Concat(Other(other)._ways));

        public Audience And(Audience other)
        {
            var theirs = Other(other)._ways;
            return new Audience(_ways.SelectMany(mine => theirs.Select(their => mine.Concat(their))));
        }

        /// <summary>Everybody this audience leaves out.</summary>
        public Audience Not()
        {
            // Not (A or B) is (not A) and (not B); not (f and g) is (not f) or (not g).
            var result = Everyone;
            foreach (var way in _ways)
                result = result.And(new Audience(way.Select(fact => new[] { fact.Opposite() })));
            return result;
        }

        public static Audience operator |(Audience a, Audience b) => a.Or(b);
        public static Audience operator &(Audience a, Audience b) => a.And(b);
        public static Audience operator !(Audience a) => a.Not();

        /// <summary>Whether a viewer belongs, given what each parameter holds on their client (a bool as 0 or 1).</summary>
        public bool Includes(Func<string, float> valueOf)
        {
            return _ways.Any(way => way.All(fact => fact.Holds(valueOf(fact.Parameter))));
        }

        /// <summary>Every fact the audience tests, once each.</summary>
        public IEnumerable<Fact> Facts => _ways.SelectMany(way => way).Distinct();

        public override string ToString()
        {
            if (IsNobody) return "nobody";
            if (IsEveryone) return "everyone";
            return string.Join(" | ", _ways.Select(way => string.Join(" & ", way.Select(fact => fact.ToString()))));
        }

        private static Audience Other(Audience other) => other ?? throw new ArgumentNullException(nameof(other));

        /// <summary>
        /// Drops what cannot happen and what says nothing new: a way whose
        /// facts exclude each other, a fact repeated, a way that only adds
        /// conditions to another.
        /// </summary>
        private static Fact[][] Tidy(IEnumerable<IEnumerable<Fact>> ways)
        {
            var kept = new List<Fact[]>();
            foreach (var way in ways)
            {
                var facts = way.Distinct().ToArray();
                var impossible = false;
                for (var i = 0; i < facts.Length && !impossible; i++)
                    for (var j = i + 1; j < facts.Length && !impossible; j++)
                        impossible = Fact.Exclude(facts[i], facts[j]);
                if (impossible) continue;
                kept.Add(facts);
            }

            // Shortest first, so that a way is only ever compared with ones no longer than itself.
            var ordered = kept.OrderBy(way => way.Length).ToList();
            var result = new List<Fact[]>();
            foreach (var way in ordered)
            {
                if (result.Any(shorter => shorter.All(way.Contains))) continue;
                result.Add(way);
            }

            return result.ToArray();
        }
    }
}
