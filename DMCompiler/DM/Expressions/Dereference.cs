using DMCompiler.Bytecode;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using DMCompiler.Compiler;
using DMCompiler.Compiler.DM.AST;

namespace DMCompiler.DM.Expressions;

// x.y.z
// x[y][z]
// x.f().y.g()[2]
// etc.
internal class Dereference : LValue {
    public abstract class Operation {
        /// <summary>
        /// Whether this operation will short circuit if the dereference equals null. (equal to x?.y)
        /// </summary>
        public required bool Safe { get; init; }

        /// <summary>
        /// The path of the l-value being dereferenced.
        /// </summary>
        public DreamPath? Path { get; init; }
    }

    public abstract class NamedOperation : Operation {
        /// <summary>
        /// The name of the identifier.
        /// </summary>
        public required string Identifier { get; init; }
    }

    public sealed class FieldOperation : NamedOperation {
        /// <summary>Whether the field is a built-in var that procs can't assign to</summary>
        public bool ReadOnly { get; init; }
    }

    public sealed class IndexOperation : Operation {
        /// <summary>
        /// The index expression. (eg. x[expr])
        /// </summary>
        public required DMExpression Index { get; init; }
    }

    public sealed class CallOperation : NamedOperation {
        /// <summary>
        /// The argument list inside the call operation's parentheses. (eg. x(args, ...))
        /// </summary>
        public required ArgumentList Parameters { get; init; }
    }

    public override DreamPath? Path { get; }
    public override DreamPath? NestedPath { get; }
    public override bool PathIsFuzzy => Path == null;
    public override DMComplexValueType ValType { get; }

    public bool IsCall => _operations[^1] is CallOperation;

    private readonly DMExpression _expression;
    private readonly Operation[] _operations;

    public override string? ReadOnlyVarName =>
        _operations[^1] is FieldOperation { ReadOnly: true } readOnlyField ? readOnlyField.Identifier : null;

    /// <summary>
    /// The AST node this was built from, which <see cref="DMProc.StashedDereferenceBase"/> and
    /// <see cref="DMProc.ReusedDereferenceBase"/> refer to
    /// </summary>
    public DMASTDereference? Source { get; init; }

    public Dereference(DMObjectTree objectTree, Location location, DreamPath? path, DMExpression expression, Operation[] operations)
        : base(location, null) {
        _expression = expression;
        Path = path;
        _operations = operations;

        if (_operations.Length == 0) {
            throw new InvalidOperationException("deref expression has no operations");
        }

        NestedPath = _operations[^1].Path;
        ValType = DetermineValType(objectTree);
    }

    private DMComplexValueType DetermineValType(DMObjectTree objectTree) {
        var type = _expression.ValType;
        var i = 0;
        while (!type.IsAnything && i < _operations.Length) {
            var operation = _operations[i++];

            if (type.TypePath is null || !objectTree.TryGetDMObject(type.TypePath.Value, out var dmObject)) {
                // We're dereferencing something without a type-path, this could be anything
                type = DMValueType.Anything;
                break;
            }

            type = operation switch {
                FieldOperation fieldOperation => dmObject.GetVariable(fieldOperation.Identifier)?.ValType ?? DMValueType.Anything,
                IndexOperation => DMValueType.Anything, // Lists currently can't be typed, this could be anything
                CallOperation callOperation => dmObject.GetProcReturnTypes(callOperation.Identifier) ?? DMValueType.Anything,
                _ => throw new InvalidOperationException("Unimplemented dereference operation")
            };
        }

        return type;
    }

    private void ShortCircuitHandler(ExpressionContext ctx, string endLabel, ShortCircuitMode shortCircuitMode) {
        if (string.IsNullOrWhiteSpace(endLabel)) {
            ctx.Compiler.Emit(WarningCode.BadExpression, Location, "Invalid short circuit attempt");
            return;
        }

        switch (shortCircuitMode) {
            case ShortCircuitMode.PopNull:
                ctx.Proc.JumpIfNull(endLabel);
                break;
            case ShortCircuitMode.KeepNull:
                ctx.Proc.JumpIfNullNoPop(endLabel);
                break;
            default:
                throw new InvalidOperationException();
        }
    }

    private void EmitOperation(ExpressionContext ctx, Operation operation, string endLabel, ShortCircuitMode shortCircuitMode) {
        if (operation.Safe) {
            ShortCircuitHandler(ctx, endLabel, shortCircuitMode);
        }

        switch (operation) {
            case FieldOperation fieldOperation:
                ctx.Proc.DereferenceField(fieldOperation.Identifier);
                break;

            case IndexOperation indexOperation:
                if (NestedPath is not null) {
                    if (ctx.ObjectTree.TryGetDMObject(NestedPath.Value, out var obj) && obj.IsSubtypeOf(DreamPath.Datum) && !obj.HasProc("operator[]")) {
                        ctx.Compiler.Emit(WarningCode.InvalidIndexOperation, Location, "Invalid index operation. datum[] index operations are not valid starting in BYOND 515.1641");
                    }
                }

                indexOperation.Index.EmitPushValue(ctx);
                ctx.Proc.DereferenceIndex();
                break;

            case CallOperation callOperation:
                var (argumentsType, argumentStackSize) = callOperation.Parameters.EmitArguments(ctx, null);
                ctx.Proc.DereferenceCall(callOperation.Identifier, argumentsType, argumentStackSize);
                break;

        default:
            throw new InvalidOperationException("Unimplemented dereference operation");
        }
    }

    /// <summary>
    /// Pushes the value our last operation acts on: the base expression with every operation but the last performed on it
    /// </summary>
    private void EmitPushLastOperand(ExpressionContext ctx, string endLabel, ShortCircuitMode shortCircuitMode) {
        if (Source != null && ctx.Proc.ReusedDereferenceBase is { } reused && ReferenceEquals(reused.Dereference, Source)) {
            // BYOND uses the object the previous statement called a proc on, without reading the vars again
            ctx.Proc.ReusedDereferenceBase = null;
            ctx.Proc.PushReferenceValue(reused.Local);
        } else {
            _expression.EmitPushValue(ctx);

            for (int i = 0; i < _operations.Length - 1; i++) {
                EmitOperation(ctx, _operations[i], endLabel, shortCircuitMode);
            }
        }

        if (Source != null && ctx.Proc.StashedDereferenceBase is { } stashed && ReferenceEquals(stashed.Dereference, Source)) {
            // Keep it for the next statement, which uses the same base
            ctx.Proc.StashedDereferenceBase = null;
            ctx.Proc.Assign(stashed.Local);
        }
    }

    public override void EmitPushValue(ExpressionContext ctx) {
        string endLabel = ctx.Proc.NewLabelName();

        EmitPushLastOperand(ctx, endLabel, ShortCircuitMode.KeepNull);
        EmitOperation(ctx, _operations[^1], endLabel, ShortCircuitMode.KeepNull);

        ctx.Proc.AddLabel(endLabel);
    }

    public override bool CanReferenceShortCircuit() {
        return _operations.Any(operation => operation.Safe);
    }

    public override DMReference EmitReference(ExpressionContext ctx, string endLabel,
        ShortCircuitMode shortCircuitMode = ShortCircuitMode.KeepNull) {
        EmitPushLastOperand(ctx, endLabel, shortCircuitMode);

        var operation = _operations[^1];

        switch (operation) {
            case FieldOperation fieldOperation:
                if (fieldOperation.Safe) {
                    ShortCircuitHandler(ctx, endLabel, shortCircuitMode);
                }

                return DMReference.CreateField(fieldOperation.Identifier);

            case IndexOperation indexOperation:
                if (NestedPath is not null) {
                    if (ctx.ObjectTree.TryGetDMObject(NestedPath.Value, out var obj) && obj.IsSubtypeOf(DreamPath.Datum) && !obj.HasProc("operator[]=")) {
                        ctx.Compiler.Emit(WarningCode.InvalidIndexOperation, Location, "Invalid index operation. datum[] index operations are not valid starting in BYOND 515.1641");
                    }
                }

                if (indexOperation.Safe) {
                    ShortCircuitHandler(ctx, endLabel, shortCircuitMode);
                }

                indexOperation.Index.EmitPushValue(ctx);
                return DMReference.ListIndex;

            case CallOperation:
                ctx.Compiler.Emit(WarningCode.BadExpression, Location,
                    "Expected field or index as reference, got proc call result");
                return default;

            default:
                throw new InvalidOperationException("Unimplemented dereference operation");
        }
    }

    public override void EmitPushInitial(ExpressionContext ctx) {
        string endLabel = ctx.Proc.NewLabelName();

        if (_expression is LValue exprLValue) {
            // We don't want this instead pushing the constant value if it's const
            exprLValue.EmitPushValueNoConstant(ctx);
        } else {
            _expression.EmitPushValue(ctx);
        }

        // Perform all except for our last operation
        for (int i = 0; i < _operations.Length - 1; i++) {
            EmitOperation(ctx, _operations[i], endLabel, ShortCircuitMode.KeepNull);
        }

        var operation = _operations[^1];

        switch (operation) {
            case FieldOperation fieldOperation:
                if (fieldOperation.Safe) {
                    ctx.Proc.JumpIfNullNoPop(endLabel);
                }

                ctx.Proc.PushString(fieldOperation.Identifier);
                ctx.Proc.Initial();
                break;

            case IndexOperation indexOperation:
                if (indexOperation.Safe) {
                    ctx.Proc.JumpIfNullNoPop(endLabel);
                }

                indexOperation.Index.EmitPushValue(ctx);
                ctx.Proc.Initial();
                break;

            case CallOperation:
                ctx.Compiler.Emit(WarningCode.BadExpression, Location,
                    "Expected field or index for initial(), got proc call result");
                break;

            default:
                throw new InvalidOperationException("Unimplemented dereference operation");
        }

        ctx.Proc.AddLabel(endLabel);
    }

    public override void EmitPushIsSaved(ExpressionContext ctx) {
        string endLabel = ctx.Proc.NewLabelName();

        if (_expression is LValue exprLValue) {
            // We don't want this instead pushing the constant value if it's const
            exprLValue.EmitPushValueNoConstant(ctx);
        } else {
            _expression.EmitPushValue(ctx);
        }

        // Perform all except for our last operation
        for (int i = 0; i < _operations.Length - 1; i++) {
            EmitOperation(ctx, _operations[i], endLabel, ShortCircuitMode.KeepNull);
        }

        var operation = _operations[^1];

        switch (operation) {
            case FieldOperation fieldOperation:
                if (fieldOperation.Safe) {
                    ctx.Proc.JumpIfNullNoPop(endLabel);
                }

                ctx.Proc.PushString(fieldOperation.Identifier);
                ctx.Proc.IsSaved();
                break;

            case IndexOperation indexOperation:
                if (indexOperation.Safe) {
                    ctx.Proc.JumpIfNullNoPop(endLabel);
                }

                indexOperation.Index.EmitPushValue(ctx);
                ctx.Proc.IsSaved();
                break;

            case CallOperation:
                ctx.Compiler.Emit(WarningCode.BadExpression, Location,
                    "Expected field or index for issaved(), got proc call result");
                break;

            default:
                throw new InvalidOperationException("Unimplemented dereference operation");
        }

        ctx.Proc.AddLabel(endLabel);
    }

    // BYOND says the nameof is invalid if the chain is not purely field operations
    public override string? GetNameof(ExpressionContext ctx) {
        return _operations.All(op => op is FieldOperation)
            ? ((FieldOperation)_operations[^1]).Identifier
            : null;
    }

    public override bool TryAsConstant(DMCompiler compiler, [NotNullWhen(true)] out Constant? constant) {
        var prevPath = _operations.Length == 1 ? _expression.Path : _operations[^2].Path;

        var operation = _operations[^1];

        if (operation is FieldOperation fieldOperation && prevPath is not null && compiler.DMObjectTree.TryGetDMObject(prevPath.Value, out var obj)) {
            var variable = obj.GetVariable(fieldOperation.Identifier);

            if (variable != null)
                return variable.TryAsConstant(compiler, out constant);
        }

        constant = null;
        return false;
    }
}

// expression::identifier
// Same as initial(expression?.identifier) except this keeps its type
internal sealed class ScopeReference(DMObjectTree objectTree, Location location, DMExpression expression, string identifier, DMVariable dmVar)
    : Initial(location, new Dereference(objectTree, location, dmVar.Type, expression, // Just a little hacky
        [
            new Dereference.FieldOperation {
                Identifier = identifier,
                Path = dmVar.Type,
                Safe = true
            }
        ])
    ) {
    public override DreamPath? Path => Expression.Path;

    public override string GetNameof(ExpressionContext ctx) => dmVar.Name;

    /// <summary>
    /// What a type sets its transform or color to, when this is for one of those: /type::transform.<br/>
    /// Unlike initial(), that's null for a type without a transform, and a color of 9 numbers has 9.
    /// </summary>
    public DMExpression? MatrixValue =>
        identifier is "transform" or "color" && expression is IConstantPath && !dmVar.IsGlobal ? dmVar.Value : null;

    public override void EmitPushValue(ExpressionContext ctx) {
        if (MatrixValue is { } matrixValue)
            matrixValue.EmitPushValue(ctx);
        else
            base.EmitPushValue(ctx);
    }

    public override bool TryAsConstant(DMCompiler compiler, [NotNullWhen(true)] out Constant? constant) {
        if (expression is Field or GlobalField && dmVar.TryAsConstant(compiler, out constant)) {
            return true;
        }

        // An atom's or image's appearance is made at runtime
        var isAppearance = identifier == "appearance" && dmVar.ValType.IsNoCompileTimeSet;

        if (dmVar.IsConst || (expression is IConstantPath && !isAppearance)) {
            return dmVar.Value!.TryAsConstant(compiler, out constant);
        }

        constant = null;
        return false;
    }
}
