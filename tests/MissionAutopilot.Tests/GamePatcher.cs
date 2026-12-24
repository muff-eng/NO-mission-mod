using System;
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
            if (name == "Mirage")
                CallWorld(module, "Mirage.NetworkBehaviour", "get_IsServer", nameof(World.IsServer));
            if (name == "UnityEngine.PhysicsModule")
                CallWorld(module, "UnityEngine.Rigidbody", "get_linearVelocity", nameof(World.GetVelocity));
            if (name == "Assembly-CSharp")
            {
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

    public static float GetTime() => Now;
    public static bool IsServer() => true;
    public static object GetPlayers(object faction) => Players(faction);
    public static object GetPosition(object unit) => Position(unit);
    public static object GetVelocity(object body) => Velocity(body);
    public static void OnEndGame(object faction, object endType) => EndGame(faction, endType);
    public static void OnSpawn(object spawner, object unit) => Spawn(spawner, unit);
    public static void OnMessage(object text) => Message(text);
}
