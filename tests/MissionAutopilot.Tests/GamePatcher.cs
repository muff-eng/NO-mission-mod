using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

/// <summary>
/// Makes copies of the game's assemblies that run without Unity. Native calls return default values,
/// and the few places where objectives touch the world or network call <see cref="World"/> or do nothing.
/// All objective, outcome, save and load code stays the game's own.
/// </summary>
internal static class GamePatcher
{
    public static void Patch(string managed, string bepInEx, string output)
    {
        Directory.CreateDirectory(output);
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managed);
        foreach (string file in Directory.GetFiles(bepInEx, "*.dll").Concat(Directory.GetFiles(managed, "*.dll")))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            // The runtime brings its own base libraries.
            if (name == "mscorlib" || name == "netstandard" || name == "System" || name.StartsWith("System.")) continue;
            string target = Path.Combine(output, Path.GetFileName(file));
            if (name != "Assembly-CSharp" && name != "Mirage" && !name.StartsWith("UnityEngine"))
            {
                File.Copy(file, target, true);
                continue;
            }
            using ModuleDefinition module = ModuleDefinition.ReadModule(file, new ReaderParameters { AssemblyResolver = resolver });
            foreach (TypeDefinition type in module.GetTypes())
                foreach (MethodDefinition method in type.Methods.Where(m => m.IsInternalCall || m.IsPInvokeImpl)) ReturnDefault(method);

            if (name == "UnityEngine.CoreModule")
                CallWorld(module, "UnityEngine.Time", "get_timeSinceLevelLoad", nameof(World.GetTime));
            if (name == "UnityEngine.CoreModule")
            {
                CallWorld(module, "UnityEngine.ScriptableObject", "CreateScriptableObjectInstanceFromType", nameof(World.CreateScriptableObject));
                CallWorld(module, "UnityEngine.Component", "get_transform", nameof(World.GetTransform));
                CallWorld(module, "UnityEngine.Component", "get_gameObject", nameof(World.GetGameObject));
                CallWorld(module, "UnityEngine.Transform", "get_localPosition", nameof(World.GetLocalPosition));
                CallWorld(module, "UnityEngine.Transform", "set_localPosition", nameof(World.SetLocalPosition));
                CallWorld(module, "UnityEngine.GameObject", "GetComponentsInternal", nameof(World.GetNoComponents));
                CallWorld(module, "UnityEngine.Mathf", "FloatToHalf", nameof(World.FloatToHalf));
                CallWorld(module, "UnityEngine.Mathf", "HalfToFloat", nameof(World.HalfToFloat));
                CallWorld(module, "UnityEngine.MonoBehaviour", "StartCoroutine", nameof(World.StartCoroutine), "IEnumerator");
            }
            if (name == "Mirage")
                CallWorld(module, "Mirage.NetworkBehaviour", "get_IsServer", nameof(World.IsServer));
            if (name == "Mirage")
            {
                // Every call to clients runs right here, like it does for a host without guests.
                CallWorld(module, "Mirage.RemoteCalls.ClientRpcSender", "ShouldInvokeLocally", nameof(World.IsServer));
                foreach (MethodDefinition send in module.GetType("Mirage.RemoteCalls.ClientRpcSender").Methods.Where(m => m.Name == "Send")) ReturnDefault(send);
            }
            if (name == "UnityEngine.PhysicsModule")
                CallWorld(module, "UnityEngine.Rigidbody", "get_linearVelocity", nameof(World.GetVelocity));
            if (name == "Assembly-CSharp")
            {
                NameFieldOwners(module.GetType("Mirage.GeneratedNetworkCode") ?? module.GetTypes().Single(t => t.Name == "GeneratedNetworkCode"));
                CallWorld(module, "FactionHQ", "GetPlayers", nameof(World.GetPlayers));
                CallWorld(module, "GlobalPositionExtensions", "GlobalPosition", nameof(World.GetPosition), "Unit");
                CallWorld(module, "FactionHQ", "DeclareEndGame", nameof(World.OnEndGame));
                CallWorld(module, "MissionMessages", "ShowMessage", nameof(World.OnMessage));
                CallWorld(module, "Spawner", "SpawnSavedUnit", nameof(World.OnSpawn));
                ReturnDefault(module.GetType("MissionManager").Methods.Single(m => m.Name == "UpdateNetworkData"));
            }
            module.Write(target);
        }
    }

    /// <summary>The network code calls inherited fields by the class that inherits them. Unity's runtime finds those, this one doesn't.</summary>
    private static void NameFieldOwners(TypeDefinition type)
    {
        foreach (Instruction instruction in type.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions))
        {
            if (!(instruction.Operand is FieldReference field) || field.DeclaringType is GenericInstanceType) continue;
            TypeDefinition owner = field.DeclaringType.Resolve();
            while (owner?.BaseType != null && owner.Fields.All(f => f.Name != field.Name)) owner = owner.BaseType.Resolve();
            FieldDefinition found = owner?.Fields.FirstOrDefault(f => f.Name == field.Name);
            if (found != null && found.DeclaringType.FullName != field.DeclaringType.FullName) instruction.Operand = type.Module.ImportReference(found);
        }
    }

    private static void ReturnDefault(MethodDefinition method)
    {
        method.IsInternalCall = false;
        method.IsPInvokeImpl = false;
        method.IsIL = true;
        method.IsManaged = true;
        method.IsPreserveSig = false;
        method.Body = new MethodBody(method) { InitLocals = true };
        ILProcessor il = method.Body.GetILProcessor();
        foreach (ParameterDefinition parameter in method.Parameters.Where(p => p.IsOut && p.ParameterType.IsByReference))
        {
            il.Emit(OpCodes.Ldarg, parameter);
            il.Emit(OpCodes.Initobj, ((ByReferenceType)parameter.ParameterType).ElementType);
        }
        if (method.ReturnType.MetadataType != MetadataType.Void)
        {
            var result = new VariableDefinition(method.ReturnType);
            method.Body.Variables.Add(result);
            il.Emit(OpCodes.Ldloc, result);
        }
        il.Emit(OpCodes.Ret);
    }

    private static void CallWorld(ModuleDefinition module, string type, string method, string hook, string firstParameter = null)
    {
        MethodDefinition definition = module.GetType(type).Methods.Single(m => m.Name == method
            && (firstParameter == null || m.Parameters[0].ParameterType.Name == firstParameter));
        definition.Body = new MethodBody(definition);
        ILProcessor il = definition.Body.GetILProcessor();
        MethodReference target = module.ImportReference(typeof(World).GetMethod(hook));
        int first = definition.HasThis ? 1 : 0;
        // Hooks take (this, first argument) boxed as objects, as far as the method has them.
        for (int i = 0; i < target.Parameters.Count; i++)
        {
            il.Emit(OpCodes.Ldarg, i);
            TypeReference argument = i < first ? definition.DeclaringType : definition.Parameters[i - first].ParameterType;
            if (argument.IsValueType) il.Emit(OpCodes.Box, argument);
        }
        il.Emit(OpCodes.Call, target);
        // Hooks can't name game types, because they are read before the patched game exists.
        if (target.ReturnType.MetadataType == MetadataType.Object) il.Emit(OpCodes.Unbox_Any, definition.ReturnType);
        il.Emit(OpCodes.Ret);
    }
}

/// <summary>The stand-in for the 3D world. Public because patched game code calls it.</summary>
public static class World
{
    public static float Now;
    public static Action<object, object> EndGame, Spawn;
    public static Action<object> Message;
    public static Func<object, object> Players, Position, Velocity;

    public static Func<object, object> Transform = _ => null;
    public static readonly Dictionary<object, object> LocalPositions = new Dictionary<object, object>();

    public static Func<object, object> GameObject = _ => null;
    public static Action<object> Coroutine = _ => { };
    public static object StartCoroutine(object owner, object routine)
    {
        Coroutine(routine);
        return null;
    }
    public static object FloatToHalf(object value) => BitConverter.HalfToUInt16Bits((Half)(float)value);
    public static object HalfToFloat(object value) => (float)BitConverter.UInt16BitsToHalf((ushort)value);
    public static Func<Type, object> ScriptableObject = _ => null;
    public static object CreateScriptableObject(object type, object _) => ScriptableObject((Type)type);
    public static object GetGameObject(object component) => GameObject(component);
    public static object GetTransform(object component) => Transform(component);
    public static object GetLocalPosition(object transform) => LocalPositions[transform];
    public static void SetLocalPosition(object transform, object position) => LocalPositions[transform] = position;
    public static object GetNoComponents(object gameObject, object type) => Array.CreateInstance((Type)type, 0);
    public static float GetTime() => Now;
    public static bool IsServer() => true;
    public static object GetPlayers(object faction) => Players(faction);
    public static object GetPosition(object unit) => Position(unit);
    public static object GetVelocity(object body) => Velocity(body);
    public static void OnEndGame(object faction, object endType) => EndGame(faction, endType);
    public static void OnSpawn(object spawner, object unit) => Spawn(spawner, unit);
    public static void OnMessage(object text) => Message(text);
}
