using OpenDreamRuntime.Procs;
using OpenDreamRuntime.Procs.Native;
using OpenDreamShared.Dream;


namespace OpenDreamRuntime.Objects.Types;

public sealed class DreamObjectGenerator(DreamObjectDefinition objectDefinition) : DreamObject(objectDefinition) {
    public IGenerator Generator { get; private set; } = default!;

    public override void Initialize(DreamProcArguments args) {
        var type = args.GetArgument(0);
        if (!type.TryGetValueAsString(out var typeStr))
            throw new DMException($"Invalid generator type {type}");

        var a = args.GetArgument(1);
        var b = args.GetArgument(2);
        var distribution = DistributionNumberToEnum((int)args.GetArgument(3).UnsafeGetValueAsFloat());

        switch (typeStr) {
            case "num":
            case "circle":
            case "sphere": {
                var left = a.UnsafeGetValueAsFloat();
                var right = (b.Type == DreamValue.DreamValueType.Float) ? b.UnsafeGetValueAsFloat() : 1f;
                var (low, high) = left <= right ? (left, right) : (right, left);

                Generator = typeStr switch {
                    "num" => new GeneratorNum(low, high, distribution),
                    "circle" => new GeneratorCircle(low, high, distribution),
                    "sphere" => new GeneratorSphere(low, high, distribution),
                    _ => throw new ArgumentOutOfRangeException()
                };

                break;
            }
            case "vector":
            case "box": {
                var low = DreamObjectVector.CreateFromValue(a, ObjectTree);
                var high = DreamObjectVector.CreateFromValue(b, ObjectTree);

                if (low.Is3D || high.Is3D)
                    Generator = typeStr == "vector"
                        ? new GeneratorVector3(low.AsVector3, high.AsVector3, distribution)
                        : new GeneratorBox3(low.AsVector3, high.AsVector3, distribution);
                else
                    Generator = typeStr == "vector"
                        ? new GeneratorVector2(low.AsVector2, high.AsVector2, distribution)
                        : new GeneratorBox2(low.AsVector2, high.AsVector2, distribution);

                low.DecRef();
                high.DecRef();
                break;
            }
            case "square":
            case "cube": {
                var low = DreamObjectVector.CreateFromValue(a, ObjectTree);
                var high = DreamObjectVector.CreateFromValue(b, ObjectTree);

                try {
                    Generator = typeStr switch {
                        "square" => new GeneratorSquare(low.AsVector2, high.AsVector2, distribution),
                        "cube" => new GeneratorCube(low.AsVector3, high.AsVector3, distribution),
                        _ => throw new ArgumentOutOfRangeException()
                    };

                    break;
                } finally {
                    low.DecRef();
                    high.DecRef();
                }
            }
            case "color": // TODO: rand() gives a color for color matrices too
                Generator = new GeneratorColor(ParseColor(a), ParseColor(b), distribution);
                break;
            default:
                throw new DMException($"Invalid generator type {type}");
        }
    }

    private static Color ParseColor(DreamValue value) {
        if (value.TryGetValueAsDreamList(out var list) && DreamProcNativeHelpers.TryParseColorMatrix(list, out var matrix))
            return GetParticleColor(matrix);

        return value.TryGetValueAsString(out var text) && ColorHelpers.TryParseColor(text, out var color) ? color : Color.White;
    }

    /// <summary>
    /// The color that particles get from a color matrix. As in BYOND, that's what the matrix makes of white.
    /// </summary>
    public static Color GetParticleColor(in ColorMatrix matrix) {
        return new Color(
            Math.Clamp(matrix.c11 + matrix.c21 + matrix.c31 + matrix.c41 + matrix.c51, 0f, 1f),
            Math.Clamp(matrix.c12 + matrix.c22 + matrix.c32 + matrix.c42 + matrix.c52, 0f, 1f),
            Math.Clamp(matrix.c13 + matrix.c23 + matrix.c33 + matrix.c43 + matrix.c53, 0f, 1f),
            Math.Clamp(matrix.c14 + matrix.c24 + matrix.c34 + matrix.c44 + matrix.c54, 0f, 1f)
        );
    }

    public T RequireType<T>() where T : IGenerator {
        if (Generator is not T casted)
            throw new Exception($"Expected generator type {typeof(T)} but got {Generator.GetType()}");

        return casted;
    }

    private GeneratorDistribution DistributionNumberToEnum(int number) {
        return number switch {
            0 => GeneratorDistribution.Uniform,
            1 => GeneratorDistribution.Normal,
            2 => GeneratorDistribution.Linear,
            3 => GeneratorDistribution.Square,
            _ => GeneratorDistribution.Uniform // Default to UNIFORM_RAND
        };
    }
}
