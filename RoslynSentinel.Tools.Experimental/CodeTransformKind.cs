using System.Text.Json.Serialization;

namespace RoslynSentinel.Tools.Experimental;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CodeTransformKind
{
    add_benchmark_stub, generate_constructor, generate_decorator_class, generate_equality_overrides,
    generate_fluent_builder, generate_path_driven_tests, generate_repository_interface,
    generate_test_scaffold, generate_test_skeleton, generate_to_string_safe
}
