using System.Diagnostics.CodeAnalysis;

namespace RoslynSentinel.Common.Utilities;

/// <summary>
/// Named selection helpers. Each name states the claim the caller makes about the candidates, so
/// the call site records why the choice is safe. Bodies call Enumerable statically so an
/// extension-syntax sweep cannot make a helper call itself.
/// </summary>
[SuppressMessage("ApiDesign", "RS0030:Do not use banned APIs", Justification = "The selection helpers wrap the banned Enumerable overloads.")]
public static class IntentSelection
{
    /// <summary>
    /// Claim: every candidate is equivalent, so any one may be returned. Equals Enumerable.First.
    /// </summary>
    public static T AnyOne<T>(this IEnumerable<T> source)
    {
        return Enumerable.First(source);
    }

    /// <summary>
    /// Claim: every candidate matching the predicate is equivalent, so any one may be returned. Equals Enumerable.First with a predicate.
    /// </summary>
    public static T AnyOne<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        return Enumerable.First(source, predicate);
    }

    /// <summary>
    /// Claim: every candidate is equivalent, so any one may be returned, or the default when there are none. Equals Enumerable.FirstOrDefault.
    /// </summary>
    public static T? AnyOneOrDefault<T>(this IEnumerable<T> source)
    {
        return Enumerable.FirstOrDefault(source);
    }

    /// <summary>
    /// Claim: every candidate matching the predicate is equivalent, so any one may be returned, or the default when none match. Equals Enumerable.FirstOrDefault with a predicate.
    /// </summary>
    public static T? AnyOneOrDefault<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        return Enumerable.FirstOrDefault(source, predicate);
    }

    /// <summary>
    /// Claim: the sequence's own order is meaningful, so its first element is the intended pick. Equals Enumerable.First.
    /// </summary>
    public static T FirstInOrder<T>(this IEnumerable<T> source)
    {
        return Enumerable.First(source);
    }

    /// <summary>
    /// Claim: the sequence's own order is meaningful, so the first element matching the predicate is the intended pick. Equals Enumerable.First with a predicate.
    /// </summary>
    public static T FirstInOrder<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        return Enumerable.First(source, predicate);
    }

    /// <summary>
    /// Claim: the sequence's own order is meaningful, so its first element is the intended pick, or the default when empty. Equals Enumerable.FirstOrDefault.
    /// </summary>
    public static T? FirstInOrderOrDefault<T>(this IEnumerable<T> source)
    {
        return Enumerable.FirstOrDefault(source);
    }

    /// <summary>
    /// Claim: the sequence's own order is meaningful, so the first element matching the predicate is the intended pick, or the default when none match. Equals Enumerable.FirstOrDefault with a predicate.
    /// </summary>
    public static T? FirstInOrderOrDefault<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        return Enumerable.FirstOrDefault(source, predicate);
    }

    /// <summary>
    /// Claim: the key orders the candidates, so the candidate with the lowest key is the intended pick. Ties keep source order (OrderBy is stable). Throws InvalidOperationException when empty.
    /// </summary>
    public static T FirstInOrderBy<T, TKey>(this IEnumerable<T> source, Func<T, TKey> key)
    {
        return Enumerable.First(Enumerable.OrderBy(source, key));
    }

    /// <summary>
    /// Claim: the key orders the candidates, so the candidate with the lowest key is the intended pick, or the default when empty. Ties keep source order (OrderBy is stable).
    /// </summary>
    public static T? FirstInOrderByOrDefault<T, TKey>(this IEnumerable<T> source, Func<T, TKey> key)
    {
        return Enumerable.FirstOrDefault(Enumerable.OrderBy(source, key));
    }

    /// <summary>
    /// Claim: the sequence's own order is meaningful, so its last element is the intended pick. Equals Enumerable.Last.
    /// </summary>
    public static T LastInOrder<T>(this IEnumerable<T> source)
    {
        return Enumerable.Last(source);
    }

    /// <summary>
    /// Claim: the sequence's own order is meaningful, so the last element matching the predicate is the intended pick. Equals Enumerable.Last with a predicate.
    /// </summary>
    public static T LastInOrder<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        return Enumerable.Last(source, predicate);
    }

    /// <summary>
    /// Claim: the sequence's own order is meaningful, so its last element is the intended pick, or the default when empty. Equals Enumerable.LastOrDefault.
    /// </summary>
    public static T? LastInOrderOrDefault<T>(this IEnumerable<T> source)
    {
        return Enumerable.LastOrDefault(source);
    }

    /// <summary>
    /// Claim: the sequence's own order is meaningful, so the last element matching the predicate is the intended pick, or the default when none match. Equals Enumerable.LastOrDefault with a predicate.
    /// </summary>
    public static T? LastInOrderOrDefault<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        return Enumerable.LastOrDefault(source, predicate);
    }

    /// <summary>
    /// Claim: exactly one candidate exists. Returns it; throws InvalidOperationException when there are zero or more than one. Equals Enumerable.Single.
    /// </summary>
    public static T ExactlyOne<T>(this IEnumerable<T> source)
    {
        return Enumerable.Single(source);
    }

    /// <summary>
    /// Claim: exactly one candidate matches the predicate. Returns it; throws InvalidOperationException when there are zero or more than one. Equals Enumerable.Single with a predicate.
    /// </summary>
    public static T ExactlyOne<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        return Enumerable.Single(source, predicate);
    }

    /// <summary>
    /// Claim: zero or one candidate exists. Returns it, or the default when there are none; throws InvalidOperationException when there are more than one. Equals Enumerable.SingleOrDefault.
    /// </summary>
    public static T? ExactlyOneOrDefault<T>(this IEnumerable<T> source)
    {
        return Enumerable.SingleOrDefault(source);
    }

    /// <summary>
    /// Claim: zero or one candidate matches the predicate. Returns it, or the default when none match; throws InvalidOperationException when more than one matches. Equals Enumerable.SingleOrDefault with a predicate.
    /// </summary>
    public static T? ExactlyOneOrDefault<T>(this IEnumerable<T> source, Func<T, bool> predicate)
    {
        return Enumerable.SingleOrDefault(source, predicate);
    }
}
