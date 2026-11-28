namespace DarkSun.Core.Objects;

/// <summary>The operation of an entry of an object's graph: what the instantiator does to rebuild it.</summary>
// orig: the operation byte of the graph entries the collector writes and the instantiator reads
public enum RdffOperation : byte
{
    /// <summary>The object itself.</summary>
    Root = 1,

    /// <summary>A record the object owns.</summary>
    Child = 2,

    /// <summary>A reference to a record that is kept elsewhere.</summary>
    Reference = 3,

    /// <summary>The next record of a chain.</summary>
    Chain = 4,
}
