using System.Diagnostics.CodeAnalysis;
using DMCompiler.Bytecode;
using DMCompiler.Compiler;
using DMCompiler.Compiler.DM.AST;
using DMCompiler.DM.Builders;
using DMCompiler.DM.Expressions;
using ScopeMode = DMCompiler.DM.Builders.DMExpressionBuilder.ScopeMode;

namespace DMCompiler.DM;

internal partial class DMCodeTree {
    public abstract class VarNode : INode {
        public UnknownReference? LastError;

        protected bool IsFirstPass => (LastError == null);

        public abstract bool TryDefineVar(DMCompiler compiler, int pass);

        protected bool TryBuildValue(ExpressionContext ctx, DMASTExpression ast, DreamPath? inferredType,
            ScopeMode scope, [NotNullWhen(true)] out DMExpression? value) {
            var exprBuilder = new DMExpressionBuilder(ctx, scope);

            value = exprBuilder.CreateIgnoreUnknownReference(ast, inferredType);
            if (value is UnknownReference unknownRef) {
                LastError = unknownRef;
                value = null;
                return false;
            }

            return true;
        }

        protected bool TrySetVariableValue(DMCompiler compiler, DMObject dmObject, DMVariable variable, DMExpression value, bool isOverride) {
            // Typechecking
            if (!variable.ValType.MatchesType(compiler, value.ValType) && !variable.ValType.IsUnimplemented && !variable.ValType.Type.HasFlag(DMValueType.NoConstFold)) {
                if (value is Null && !isOverride) {
                    compiler.Emit(WarningCode.ImplicitNullType, value.Location, $"{dmObject.Path}.{variable.Name}: Variable is null but not explicitly typed as nullable, append \"|null\" to \"as\". Implicitly treating as nullable.");
                    variable.ValType |= DMValueType.Null;
                } else if (!compiler.Settings.SkipAnythingTypecheck || !variable.ValType.IsAnything) {
                    compiler.Emit(WarningCode.InvalidVarType, value.Location, $"{dmObject.Path}.{variable.Name}: Invalid var value type {value.ValType}, expected {variable.ValType}");
                }
            }

            if (value is ScopeReference { MatrixValue: { } matrixValue })
                value = matrixValue;

            DMExpression? constant = value.TryAsConstant(compiler, out var constantValue) ? constantValue
                : BuiltinVarValues.IsConstantMatrix(compiler, dmObject, variable.Name, value) ? value
                : null;
            if (constant != null) {
                variable.Value = constant;

                // Overrides that are defined out of order need an opportunity for the parent to perform runtime initializations
                if (isOverride && IsFirstPass && !dmObject.IsRuntimeInitialized(variable.Name)) return false;

                // We want to continue with putting this in the init proc if a base type initializes it to another value
                if (!isOverride || !dmObject.IsRuntimeInitialized(variable.Name)) {
                    return true;
                }
            } else if (variable.IsConst) {
                compiler.Emit(WarningCode.HardConstContext, value.Location, "Value of const var must be a constant");
                return true;
            } else if (!IsValidRightHandSide(compiler, dmObject, value)) {
                compiler.Emit(WarningCode.BadExpression, value.Location,
                    $"Invalid initial value for \"{variable.Name}\"");
                return true;
            }

            var initLoc = value.Location;
            var field = new Field(initLoc, variable, variable.ValType);
            var assign = new Assignment(initLoc, field, value);

            variable.Value = new Null(Location.Internal);
            dmObject.InitializationProcAssignments.Add((variable.Name, assign));
            return true;
        }

        /// <returns>Whether the given value can be used as an instance variable's initial value</returns>
        private bool IsValidRightHandSide(DMCompiler compiler, DMObject dmObject, DMExpression value) {
            return value switch {
                //TODO: A better way of handling procs evaluated at compile time
                ProcCall procCall => procCall.GetTargetProc(compiler, dmObject).Proc?.Name switch {
                    "generator" => true,
                    "matrix" => true,
                    "icon" => true,
                    "file" => true,
                    "sound" => true,
                    "nameof" => true,
                    "filter" => true,
                    "vector" => true,
                    _ => false
                },

                AList => true,
                List => true,
                DimensionalList => true,
                NewList => true,
                NewPath => true,
                Rgb => true,
                // TODO: Check for circular reference loops here
                // (Note that we do accidentally support global-field access somewhat when it gets const-folded by TryAsConstant before we get here)
                GlobalField => false,
                _ => false
            };
        }
    }

    private class ObjectVarNode(DreamPath owner, DMASTObjectVarDefinition varDef) : VarNode {
        private string VarName => varDef.Name;
        private bool IsStatic => varDef.IsStatic;

        private bool _defined;

        public override bool TryDefineVar(DMCompiler compiler, int pass) {
            if (_defined)
                return true;
            if (!compiler.DMObjectTree.TryGetDMObject(owner, out var dmObject))
                return false;

            if (!IsStatic && varDef.Location.InDMStandard)
                compiler.DMCodeTree._builtinVars[(dmObject.Path, VarName)] = varDef.ValType.IsRuntimeOnly;

            if (CheckCantDefine(compiler, dmObject)) {
                _defined = true;
                return true;
            }

            if (IsStatic) {
                return HandleGlobalVar(compiler, dmObject, pass);
            } else {
                return HandleInstanceVar(compiler, dmObject);
            }
        }

        public override string ToString() {
            return varDef.IsStatic ? $"var/static/{VarName}" : $"var/{VarName}";
        }

        private bool HandleGlobalVar(DMCompiler compiler, DMObject dmObject, int pass) {
            var scope = IsFirstPass ? ScopeMode.FirstPassStatic : ScopeMode.Static;
            if (!TryBuildValue(new(compiler, dmObject, compiler.GlobalInitProc), varDef.Value, varDef.Type, scope, out var value))
                return false;

            int globalId = compiler.DMObjectTree.CreateGlobal(out DMVariable global, varDef.Type, VarName, varDef.IsConst,
                varDef.IsFinal, varDef.ValType);

            dmObject.AddGlobalVariable(global, globalId);
            _defined = true;
            if (!varDef.Location.InDMStandard)
                compiler.DMCodeTree._userVars.Add((dmObject, VarName, varDef.Location));

            if (value.TryAsConstant(compiler, out var constant)) {
                global.Value = constant;
                return true;
            } else if (!global.IsConst) {
                // Starts out as null, gets initialized by the global init proc
                global.Value = new Null(Location.Internal);
            } else {
                compiler.Emit(WarningCode.HardConstContext, value.Location, "Constant initializer required");
            }

            // Initialize its value in the global init proc
            compiler.VerbosePrint($"Adding {dmObject.Path}/var/static/{global.Name} to global init on pass {pass}");
            compiler.GlobalInitProc.DebugSource(value.Location);
            value.EmitPushValue(new(compiler, dmObject, compiler.GlobalInitProc));
            compiler.GlobalInitProc.Assign(DMReference.CreateGlobal(globalId));
            compiler.GlobalInitProc.Pop();
            return true;
        }

        private bool HandleInstanceVar(DMCompiler compiler, DMObject dmObject) {
            if (!TryBuildValue(new(compiler, dmObject, null), varDef.Value, varDef.Type, ScopeMode.Normal, out var value))
                return false;

            var variable = new DMVariable(varDef.Type, VarName, false, varDef.IsConst, varDef.IsFinal, varDef.IsTmp, varDef.ValType);
            dmObject.AddVariable(variable);
            _defined = true;
            if (!varDef.Location.InDMStandard)
                compiler.DMCodeTree._userVars.Add((dmObject, VarName, varDef.Location));

            return TrySetVariableValue(compiler, dmObject, variable, value, false);
        }

        private bool CheckCantDefine(DMCompiler compiler, DMObject dmObject) {
            if (!compiler.Settings.NoStandard) {
                var inStandard = varDef.Location.InDMStandard;

                // "type" and "tag" can only be defined in DMStandard
                if (VarName is "type" or "tag" && !inStandard) {
                    compiler.Emit(WarningCode.InvalidVarDefinition, varDef.Location,
                        $"Cannot redefine built-in var \"{VarName}\"");
                    return true;
                }

                // Vars on /world, /list, and /alist can only be defined in DMStandard
                if ((dmObject.Path == DreamPath.World || dmObject.Path == DreamPath.List || dmObject.Path == DreamPath.AList) && !inStandard) {
                    compiler.Emit(WarningCode.InvalidVarDefinition, varDef.Location,
                        $"Cannot define a var on type {dmObject.Path}");
                    return true;
                }
            }

            //DMObjects store two bundles of variables; the statics in GlobalVariables and the non-statics in Variables.
            if (dmObject.HasGlobalVariable(VarName)) {
                compiler.Emit(WarningCode.InvalidVarDefinition, varDef.Location,
                    $"Duplicate definition of static var \"{VarName}\"");
                return true;
            } else if (!IsStatic && varDef.Location.InDMStandard && dmObject.DeclaresVariable(VarName)) {
                // DMStandard may redeclare an inherited var with a narrower type, like /turf's loc being an /area,
                // or with other flags, like /mutable_appearance's loc only existing at runtime
                if (!dmObject.Variables.ContainsKey(VarName))
                    RedeclareInheritedVar(compiler, dmObject);

                return true;
            } else if (dmObject.HasLocalVariable(VarName)) {
                if (BuiltinVarOwner(compiler, dmObject) is { } builtinOwner) {
                    compiler.Emit(WarningCode.BuiltinVarRedefinition, varDef.Location,
                        $"Cannot redefine built-in var \"{VarName}\" of {builtinOwner}");
                    return true;
                }

                var variable = dmObject.GetVariable(VarName);
                if(variable!.Value is not null)
                    compiler.Emit(WarningCode.InvalidVarDefinition, varDef.Location,
                    $"Duplicate definition of var \"{VarName}\". Previous definition at {variable.Value.Location}");
                else
                    compiler.Emit(WarningCode.InvalidVarDefinition, varDef.Location,
                    $"Duplicate definition of var \"{VarName}\"");

                return true;
            } else if (IsStatic && VarName == "vars" && dmObject == compiler.DMObjectTree.Root) {
                compiler.Emit(WarningCode.InvalidVarDefinition, varDef.Location, "Duplicate definition of global.vars");
                return true;
            }

            return false;
        }

        /// <summary>The type DMStandard declares this var on, if this type has it from DMStandard</summary>
        private DreamPath? BuiltinVarOwner(DMCompiler compiler, DMObject dmObject) {
            for (DMObject? type = dmObject; type != null; type = type.Parent) {
                if (compiler.DMCodeTree._builtinVars.TryGetValue((type.Path, VarName), out var runtimeOnly))
                    return runtimeOnly ? null : type.Path;
            }

            return null;
        }

        /// <summary>
        /// Gives an inherited var this declaration's flags on this type and its subtypes, and its type if it has one,
        /// which must be a subtype of the inherited var's
        /// </summary>
        private void RedeclareInheritedVar(DMCompiler compiler, DMObject dmObject) {
            var inherited = InheritedDeclaration(dmObject.Parent!);
            if (varDef.Type is { } narrowerType && inherited.Type is { } inheritedType && narrowerType != inheritedType &&
                (!compiler.DMObjectTree.TryGetDMObject(narrowerType, out var narrowerObject) ||
                 !narrowerObject.IsSubtypeOf(inheritedType))) {
                compiler.Emit(WarningCode.InvalidVarDefinition, varDef.Location,
                    $"{dmObject.Path}.{VarName} can only be redeclared as a subtype of {inheritedType}, not {narrowerType}");
                return;
            }

            dmObject.InheritedVarTypes[VarName] = new DMVariable(inherited) {
                Type = varDef.Type ?? inherited.Type,
                ValType = varDef.ValType
            };
        }

        /// <summary>The nearest declaration of this var, runtime-only or not</summary>
        private DMVariable InheritedDeclaration(DMObject type) {
            for (DMObject? t = type; t != null; t = t.Parent) {
                if (t.InheritedVarTypes.TryGetValue(VarName, out var variable) || t.Variables.TryGetValue(VarName, out variable))
                    return variable;
            }

            throw new InvalidOperationException($"{type.Path} doesn't declare {VarName}");
        }
    }

    private class ObjectVarOverrideNode(DreamPath owner, DMASTObjectVarOverride varOverride) : VarNode {
        private string VarName => varOverride.VarName;

        /// <summary>Whether the type lacked the var on the last pass, which is an error if it still does at the end</summary>
        public bool IsUndefined { get; private set; }

        public DMASTObjectVarOverride Override => varOverride;

        private bool _finished;
        private bool _valueChecked;

        public override bool TryDefineVar(DMCompiler compiler, int pass) {
            if (_finished)
                return true;
            if (!compiler.DMObjectTree.TryGetDMObject(owner, out var dmObject))
                return false;

            DMVariable? variable = null;
            if (dmObject.HasLocalVariable(VarName)) {
                variable = dmObject.GetVariable(VarName);
                IsUndefined = false;
            } else if (dmObject.HasGlobalVariable(VarName)) {
                compiler.Emit(WarningCode.StaticOverride, varOverride.Location,
                    $"var \"{VarName}\" cannot be overridden - it is a global var");
                _finished = true;
                return true;
            }

            if (variable == null) {
                IsUndefined = true; // For now: it may yet be defined on a later pass
                return false;
            } else if (variable.IsConst) {
                compiler.Emit(WarningCode.WriteToConstant, varOverride.Location,
                    $"Var \"{VarName}\" is const and cannot be modified");
                _finished = true;
                return true;
            } else if (variable.IsFinal) {
                compiler.Emit(WarningCode.FinalOverride, varOverride.Location,
                    $"Var \"{VarName}\" is final and cannot be modified");
                _finished = true;
                return true;
            } else if (variable.ValType.IsCompileTimeReadOnly) {
                compiler.Emit(WarningCode.WriteToConstant, varOverride.Location,
                    $"Var \"{VarName}\" is a native read-only value which cannot be modified");
                _finished = true;
                return true;
            } else if (!varOverride.Location.InDMStandard && (variable.ValType.IsNoCompileTimeSet ||
                       // BYOND lets a subtype of /client set these, but not /client itself
                       (dmObject.Path == DreamPath.Client && VarName is "key" or "mob"))) {
                compiler.Emit(WarningCode.ReadOnlyBuiltinVar, varOverride.Location,
                    $"Var \"{VarName}\" may not be set at compile-time");
                _finished = true;
                return true;
            }

            variable = new DMVariable(variable);

            if (!TryBuildValue(new(compiler, dmObject, null), varOverride.Value, variable.Type, ScopeMode.Normal, out var value))
                return false;

            if (!_valueChecked && !varOverride.Location.InDMStandard && !compiler.Settings.NoStandard) {
                _valueChecked = true; // This may run again on a later pass
                if (BuiltinVarValues.Check(compiler, dmObject, VarName, value) is { } valueError)
                    compiler.Emit(WarningCode.InvalidBuiltinVarValue, varOverride.Location,
                        $"{dmObject.Path}.{VarName}: {valueError}");
            }

            dmObject.VariableOverrides[variable.Name] = variable;
            _finished = TrySetVariableValue(compiler, dmObject, variable, value, true);

            return _finished;
        }

        public override string ToString() {
            return $"{varOverride.VarName} {{override}}";
        }
    }

    private class ProcGlobalVarNode(DreamPath owner, DMProc proc, DMASTProcStatementVarDeclaration varDecl) : VarNode {
        private bool _defined;

        public override bool TryDefineVar(DMCompiler compiler, int pass) {
            if (_defined)
                return true;
            if (!compiler.DMObjectTree.TryGetDMObject(owner, out var dmObject))
                return false;

            DMExpression? value = null;
            if (varDecl.Value != null) {
                var scope = IsFirstPass ? ScopeMode.FirstPassStatic : ScopeMode.Static;
                if (!TryBuildValue(new(compiler, dmObject, proc), varDecl.Value, varDecl.Type, scope, out value))
                    return false;
            }

            int globalId = compiler.DMObjectTree.CreateGlobal(out DMVariable global, varDecl.Type, varDecl.Name, varDecl.IsConst,
                false, varDecl.ValType);

            global.Value = new Null(Location.Internal);
            proc.AddGlobalVariable(global, globalId);
            _defined = true;

            if (value != null) {
                // Initialize its value in the global init proc
                compiler.VerbosePrint($"Adding {dmObject.Path}/proc/{proc.Name}/var/static/{global.Name} to global init on pass {pass}");
                compiler.GlobalInitProc.DebugSource(value.Location);
                value.EmitPushValue(new(compiler, dmObject, compiler.GlobalInitProc));
                compiler.GlobalInitProc.Assign(DMReference.CreateGlobal(globalId));
                compiler.GlobalInitProc.Pop();
            }

            return true;
        }

        public override string ToString() {
            return $"var/static/{varDecl.Name}";
        }
    }

    public void AddObjectVar(DreamPath owner, DMASTObjectVarDefinition varDef) {
        var node = GetDMObjectNode(owner);
        var varNode = new ObjectVarNode(owner, varDef);

        node.Children.Add(varNode);
        _waitingNodes.Add(varNode);
    }

    public void AddObjectVarOverride(DreamPath owner, DMASTObjectVarOverride varOverride) {
        var node = GetDMObjectNode(owner);

        // parent_type is not an actual var override, and must be applied as soon as the object is created
        if (varOverride.VarName == "parent_type") {
            if (varOverride.Value is not DMASTConstantPath parentType) {
                _compiler.Emit(WarningCode.BadExpression, varOverride.Value.Location, "Expected a constant path");
                return;
            }

            if (_parentTypes.ContainsKey(owner)) {
                _compiler.Emit(WarningCode.InvalidOverride, varOverride.Location,
                    $"{owner} already has its parent_type set. This override is ignored.");
                return;
            }

            CheckParentType(parentType.Value.Path, varOverride.Location);
            _parentTypes.Add(owner, parentType.Value.Path);
            return;
        }

        var varNode = new ObjectVarOverrideNode(owner, varOverride);
        node.Children.Add(varNode);
        _waitingNodes.Add(varNode);
    }
}
