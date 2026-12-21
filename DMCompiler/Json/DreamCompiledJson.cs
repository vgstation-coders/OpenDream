namespace DMCompiler.Json;

public sealed class DreamCompiledJson {
    public required DreamCompiledJsonMetadata Metadata { get; set; }
    public required List<string> Strings { get; set; }
    public string[]? Resources { get; set; }
    public int[]? GlobalProcs { get; set; }
    public GlobalListJson? Globals { get; set; }
    public ProcDefinitionJson? GlobalInitProc { get; set; }
    public List<DreamMapJson>? Maps { get; set; }
    public string? Interface { get; set; }

    /// <summary>
    /// Not BYOND behaviour: skins other than <see cref="Interface"/> that players can pick, from the game's other included
    /// .dmf files. Relative to the output file, as <see cref="Interface"/> is.
    /// </summary>
    public string[]? AlternateInterfaces { get; set; }
    public required DreamTypeJson[] Types { get; set; }
    public required ProcDefinitionJson[] Procs { get; set; }

    public required Dictionary<Compiler.WarningCode, Compiler.ErrorLevel> OptionalErrors { get; set; }
}

public sealed class DreamCompiledJsonMetadata {
    /// <summary>
    ///  Hash of all the <c>DreamProcOpcode</c>s
    /// </summary>
    public required string Version { get; set; }
}
