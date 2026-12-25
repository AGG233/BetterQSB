using System;
using System.IO;
using System.Linq;
using Mono.Cecil;

// Verify the woven overlay against the original mod's unchanged assemblies.
static class References
{
	static void Main(string[] args)
	{
		// Desktop Mono supplies facades that Unity does not. Check the codec's own
		// references against the game library before using Mono's normal resolver.
		using (var core = ModuleDefinition.ReadModule(args[1]))
		using (var codec = ModuleDefinition.ReadModule(Path.Combine(args[0], "Concentus.dll")))
		{
			if (codec.AssemblyReferences.Count != 1 || codec.AssemblyReferences[0].FullName != core.Assembly.Name.FullName)
				throw new Exception("Unexpected Concentus runtime dependency");
			foreach (var type in codec.GetTypeReferences())
				if (core.GetType(type.FullName) == null)
					throw new Exception("Missing game runtime type " + type.FullName);
			Console.WriteLine("PASS Concentus dependencies resolved against game mscorlib");
		}

		var resolver = new DefaultAssemblyResolver();
		resolver.AddSearchDirectory(args[0]);
		var options = new ReaderParameters { AssemblyResolver = resolver };
		var packages = new[] { "QSB", "QSB-NH", "Concentus", "SteamTransport", "Mirror", "Mirror.Components",
			"Mirror.Transports", "Telepathy", "kcp2k", "UniTask", "com.rlabrecque.steamworks.net" };
		var count = 0;
		foreach (var file in Directory.GetFiles(args[0], "QSB*.dll"))
		using (var module = ModuleDefinition.ReadModule(file, options))
		{
			foreach (var member in module.GetMemberReferences())
			{
				if (member.DeclaringType == null || !packages.Contains(member.DeclaringType.Scope.Name)) continue;
				if (member.Resolve() == null) throw new Exception("Unresolved " + member);
				count++;
			}
		}
		if (count == 0) throw new Exception("No references checked");
		Console.WriteLine($"PASS {count} references resolved against patched stock QSB");
	}
}
