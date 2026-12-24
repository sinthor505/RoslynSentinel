using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using NUnit.Framework;
using RoslynSentinel.Common;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("Ratchet")]
public sealed class ReturnShapeClassifierTests
{
    [TestCase(nameof(Shapes.VoidMethod), ReturnShape.NoResult)]
    [TestCase(nameof(Shapes.TaskOnly), ReturnShape.NoResult)]
    [TestCase(nameof(Shapes.ValueTaskOnly), ReturnShape.NoResult)]
    [TestCase(nameof(Shapes.TaskOfRoot), ReturnShape.Root)]
    [TestCase(nameof(Shapes.TaskOfNullableBool), ReturnShape.Primitive)]
    [TestCase(nameof(Shapes.NullableValueTuple), ReturnShape.Tuple)]
    [TestCase(nameof(Shapes.ObjectReturn), ReturnShape.Object)]
    [TestCase(nameof(Shapes.TaskOfObject), ReturnShape.Object)]
    [TestCase(nameof(Shapes.TypeParameter), ReturnShape.Other)]
    [TestCase(nameof(Shapes.PlainValueTuple), ReturnShape.Tuple)]
    [TestCase(nameof(Shapes.RootRecord), ReturnShape.Root)]
    [TestCase(nameof(Shapes.Symbol), ReturnShape.RoslynExempt)]
    [TestCase(nameof(Shapes.SymbolList), ReturnShape.RoslynExempt)]
    [TestCase(nameof(Shapes.SymbolArray), ReturnShape.RoslynExempt)]
    [TestCase(nameof(Shapes.SyntheticArray), ReturnShape.Collection)]
    [TestCase(nameof(Shapes.StringArray), ReturnShape.Collection)]
    [TestCase(nameof(Shapes.Plain), ReturnShape.NamedWithoutRoot)]
    [TestCase(nameof(Shapes.Enumeration), ReturnShape.Primitive)]
    [TestCase(nameof(Shapes.DictionarySubclass), ReturnShape.NamedWithoutRoot)]
    [TestCase(nameof(Shapes.StringList), ReturnShape.Collection)]
    [TestCase(nameof(Shapes.ReadOnlyClassList), ReturnShape.Collection)]
    [TestCase(nameof(Shapes.SymbolDictionary), ReturnShape.Collection)]
    [TestCase(nameof(Shapes.NonGenericEnumerable), ReturnShape.Collection)]
    [TestCase(nameof(Shapes.Text), ReturnShape.Primitive)]
    [TestCase(nameof(Shapes.Flag), ReturnShape.Primitive)]
    [TestCase(nameof(Shapes.BclEnum), ReturnShape.Primitive)]
    [TestCase(nameof(Shapes.RegexValue), ReturnShape.Other)]
    public void Classify_ReturnsTheShape(string methodName, ReturnShape expected)
    {
        var declared = typeof(Shapes).GetMethod(methodName)!.ReturnType;

        Assert.That(ReturnShapeClassifier.Classify(declared), Is.EqualTo(expected));
    }

    [Test]
    public void Classify_OperationSuccessType_IsRoot()
    {
        Assert.That(ReturnShapeClassifier.Classify(typeof(Task<SyntheticSuccess>)), Is.EqualTo(ReturnShape.Root));
    }

    [Test]
    public void IsViolation_IsTrueForTheSixViolationShapes()
    {
        var violations = new HashSet<ReturnShape>
        {
            ReturnShape.NamedWithoutRoot,
            ReturnShape.Collection,
            ReturnShape.Primitive,
            ReturnShape.Tuple,
            ReturnShape.Object,
            ReturnShape.Other,
        };

        foreach (var shape in Enum.GetValues<ReturnShape>())
        {
            Assert.That(ReturnShapeClassifier.IsViolation(shape), Is.EqualTo(violations.Contains(shape)), shape.ToString());
        }
    }

    [Test]
    public void Label_IsDistinctPerShape()
    {
        var labels = Enum.GetValues<ReturnShape>().Select(ReturnShapeClassifier.Label).ToList();

        Assert.That(labels.Distinct().Count(), Is.EqualTo(labels.Count));
    }

    public sealed record SyntheticRoot : IOperationResult
    {
        public ResultStatus Status => default;
    }

    private sealed record SyntheticSuccess : IOperationSuccess;

    public sealed class SyntheticClass
    {
    }

    public enum SyntheticEnum
    {
        A,
    }

    public sealed class SyntheticDictionary : Dictionary<string, string>
    {
    }

    private sealed class Shapes
    {
        public void VoidMethod()
        {
        }

        public Task TaskOnly() => Task.CompletedTask;

        public ValueTask ValueTaskOnly() => ValueTask.CompletedTask;

        public Task<SyntheticRoot> TaskOfRoot() => Task.FromResult(new SyntheticRoot());

        public Task<bool?> TaskOfNullableBool() => Task.FromResult<bool?>(null);

        public (int, string)? NullableValueTuple() => null;

        public object ObjectReturn() => new();

        public Task<object> TaskOfObject() => Task.FromResult<object>(new());

        public T TypeParameter<T>() => default!;

        public (int, string) PlainValueTuple() => (0, string.Empty);

        public SyntheticRoot RootRecord() => new();

        public ISymbol Symbol() => null!;

        public List<ISymbol> SymbolList() => new();

        public ISymbol[] SymbolArray() => [];

        public SyntheticClass[] SyntheticArray() => [];

        public string[] StringArray() => [];

        public SyntheticClass Plain() => new();

        public SyntheticEnum Enumeration() => default;

        public SyntheticDictionary DictionarySubclass() => new();

        public List<string> StringList() => new();

        public IReadOnlyList<SyntheticClass> ReadOnlyClassList() => [];

        public Dictionary<ISymbol, string> SymbolDictionary() => new(SymbolEqualityComparer.Default);

        public System.Collections.IEnumerable NonGenericEnumerable() => Array.Empty<int>();

        public string Text() => string.Empty;

        public bool Flag() => false;

        public DayOfWeek BclEnum() => default;

        public Regex RegexValue() => null!;
    }
}
