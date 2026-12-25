using Mirror.Weaver;
using Mono.Cecil;
using Mono.Cecil.Cil;
using System;
using System.IO;

namespace MirrorWeaver;

public class ConsoleLogger : Logger
{
	public void Warning(string message) => Warning(message, null);

	public void Warning(string message, MemberReference mr)
	{
		if (mr != null)
		{
			message = $"{message} (at {mr})";
		}

		Console.WriteLine(message);
	}

	public void Error(string message) => Error(message, null);

	public void Error(string message, MemberReference mr)
	{
		if (mr != null)
		{
			message = $"{message} (at {mr})";
		}

		Console.Error.WriteLine(message);
	}
}

public static class Program
{
	// The portable Concentus build references .NET facade DLLs absent from Unity.
	// All the framework types it uses live in the game's mscorlib.
	private static void PrepareConcentus(string input, string output)
	{
		using var core = ModuleDefinition.ReadModule(Path.Combine(AppContext.BaseDirectory, "mscorlib.dll"));
		using var codec = ModuleDefinition.ReadModule(input);
		var reference = AssemblyNameReference.Parse(core.Assembly.Name.FullName);
		foreach (var type in codec.GetTypeReferences())
		{
			if (core.GetType(type.FullName) == null)
			{
				throw new InvalidOperationException($"Concentus requires {type.FullName} outside the game's mscorlib.");
			}

			if (!type.IsNested)
			{
				type.Scope = reference;
			}
		}

		codec.AssemblyReferences.Clear();
		codec.AssemblyReferences.Add(reference);
		codec.Write(output);
	}

	public static void Main(string[] args)
	{
		if (args.Length == 3 && args[0] == "--prepare-concentus")
		{
			PrepareConcentus(args[1], args[2]);
			return;
		}

		var qsbDll = args[0];

		var resolver = new DefaultAssemblyResolver();
		resolver.AddSearchDirectory(Path.GetDirectoryName(qsbDll));
		AssemblyDefinition assembly = null;
		try
		{
			assembly = AssemblyDefinition.ReadAssembly(qsbDll, new ReaderParameters
			{
				ReadWrite = true,
				AssemblyResolver = resolver,
				SymbolReaderProvider = new DefaultSymbolReaderProvider(false)
			});
		}
		catch (SymbolsNotMatchingException)
		{
			assembly = AssemblyDefinition.ReadAssembly(qsbDll, new ReaderParameters
			{
				ReadWrite = true,
				AssemblyResolver = resolver
			});
		}

		var log = new ConsoleLogger();
		var weaver = new Weaver(log);
		if (!weaver.Weave(assembly, resolver, out var modified))
		{
			Environment.Exit(1);
		}

		if (modified)
		{
			assembly.Write(new WriterParameters { WriteSymbols = assembly.MainModule.HasSymbols });
		}
	}
}
