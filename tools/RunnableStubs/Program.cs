// stubfix <in.dll> <out.dll> [Type::Method ...]
// Without a list: every method of a throw-only reference stub gets a body that does nothing and returns the default.
// With a list: only those methods (string results return ""). For the offline ProfileAudit harness only.
// stubfix --externals <in.dll> <out.dll>: every engine call without a body does nothing (a mod's setup code asks for icons,
// random numbers and the like).
// stubfix --private-access <in.dll> <out.dll> <game dll folder> <assembly names...>: the DLL may use those assemblies' private members, as the
// game's runtime lets every mod do (.NET checks the access unless the DLL carries IgnoresAccessChecksTo).
using Mono.Cecil;
using Mono.Cecil.Cil;
if (args[0] == "--private-access") { PrivateAccess(args[1], args[2], args[3], args.Skip(4)); return; }
if (args[0] == "--externals") args = args.Skip(1).Append("--externals").ToArray();
var asm = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { ReadWrite = false, AssemblyResolver = Resolver(args[0]) });
var only = args.Skip(2).ToHashSet();
bool externals = only.Contains("--externals");
int n = 0;
foreach (var type in asm.MainModule.GetTypes())
    foreach (var m in type.Methods)
    {
        var name = $"{type.FullName}::{m.Name}";
        if (externals ? m.HasBody || !m.IsInternalCall : only.Count > 0 && !only.Contains(name)) continue;
        // ★ v0.3.22: Unity extern getters (Time.frameCount) have no IL body. Only an explicitly named
        // internal call may acquire one; default reference-stub rewriting still leaves externs alone.
        if (!m.HasBody)
        {
            if (only.Count == 0 || !m.IsInternalCall) continue;
            m.Body = new MethodBody(m);
        }
        // a reference stub can carry an internal call with a placeholder body, which the runtime rejects
        m.ImplAttributes &= ~MethodImplAttributes.InternalCall;
        var body = m.Body;
        body.Instructions.Clear(); body.ExceptionHandlers.Clear(); body.Variables.Clear();
        var il = body.GetILProcessor();
        if (m.IsConstructor && !m.IsStatic)
        {
            var baseType = type.BaseType;
            if (baseType != null && !type.IsValueType)
            {
                var baseCtor = new MethodReference(".ctor", asm.MainModule.TypeSystem.Void, baseType) { HasThis = true };
                il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, asm.MainModule.ImportReference(baseCtor));
            }
        }
        else if (m.ReturnType.MetadataType == MetadataType.String) il.Emit(OpCodes.Ldstr, "");
        else if (m.ReturnType.MetadataType != MetadataType.Void)
        {
            if (m.ReturnType.IsValueType || m.ReturnType.IsGenericParameter)
            {
                var v = new VariableDefinition(m.ReturnType); body.Variables.Add(v); body.InitLocals = true;
                il.Emit(OpCodes.Ldloca, v); il.Emit(OpCodes.Initobj, m.ReturnType); il.Emit(OpCodes.Ldloc, v);
            }
            else il.Emit(OpCodes.Ldnull);
        }
        il.Emit(OpCodes.Ret); n++;
        if (only.Count > 0 && !externals) Console.WriteLine($"  {name}");
    }
asm.Write(args[1]);
Console.WriteLine($"{n} bodies replaced");

static void PrivateAccess(string input, string output, string gameFolder, IEnumerable<string> names)
{
    var resolver = new DefaultAssemblyResolver();
    resolver.AddSearchDirectory(gameFolder);
    var target = AssemblyDefinition.ReadAssembly(input, new ReaderParameters { AssemblyResolver = resolver });
    var module = target.MainModule;
    // the game's own libraries are not all signed; its runtime does not compare the tokens
    foreach (var reference in module.AssemblyReferences)
    {
        var file = Path.Combine(gameFolder, reference.Name + ".dll");
        if (reference.PublicKeyToken?.Length > 0 && File.Exists(file))
            using (var dll = AssemblyDefinition.ReadAssembly(file))
                if (dll.Name.PublicKeyToken == null || dll.Name.PublicKeyToken.Length == 0) reference.PublicKeyToken = null;
    }
    // a field named through a derived class: the game's runtime looks in the base classes too, .NET does not
    foreach (var type in module.GetTypes())
        foreach (var m in type.Methods.Where(m => m.HasBody))
            foreach (var instruction in m.Body.Instructions)
                if (instruction.Operand is FieldReference field && !(field is FieldDefinition) && !field.DeclaringType.IsGenericInstance)
                {
                    FieldDefinition found = null;
                    for (var owner = field.DeclaringType.Resolve(); owner != null && found == null; owner = owner.BaseType?.Resolve())
                    {
                        found = owner.Fields.FirstOrDefault(f => f.Name == field.Name);
                        if (owner.BaseType is GenericInstanceType) break;
                    }
                    if (found != null && found.DeclaringType.FullName != field.DeclaringType.FullName)
                        instruction.Operand = module.ImportReference(found);
                }
    // a DLL compiled with a publicizer already defines the attribute
    var existing = module.GetType("System.Runtime.CompilerServices.IgnoresAccessChecksToAttribute");
    var attribute = existing ?? new TypeDefinition("System.Runtime.CompilerServices", "IgnoresAccessChecksToAttribute",
        TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
        new TypeReference("System", "Attribute", module, module.TypeSystem.CoreLibrary));
    var ctor = existing?.Methods.First(m => m.IsConstructor && m.Parameters.Count == 1);
    if (ctor == null)
    {
        ctor = new MethodDefinition(".ctor", MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName |
        MethodAttributes.RTSpecialName, module.TypeSystem.Void);
    ctor.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
    var il = ctor.Body.GetILProcessor();
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Call, new MethodReference(".ctor", module.TypeSystem.Void, attribute.BaseType) { HasThis = true });
    il.Emit(OpCodes.Ret);
    attribute.Methods.Add(ctor);
    module.Types.Add(attribute);
    }
    foreach (var name in names)
        target.CustomAttributes.Add(new CustomAttribute(ctor) { ConstructorArguments = { new CustomAttributeArgument(module.TypeSystem.String, name) } });
    target.Write(output);
}

static IAssemblyResolver Resolver(string path)
{
    var r = new DefaultAssemblyResolver();
    r.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
    return r;
}
