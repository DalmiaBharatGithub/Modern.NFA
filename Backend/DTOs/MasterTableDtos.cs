namespace NFA.Api.DTOs;

/// <summary>Metadata describing one master table for the generic maintenance screen.</summary>
public sealed record MasterTableMetaDto(
    string Key, string Title, string Pk, bool PkIdentity, bool HasActive,
    IReadOnlyList<MasterColumnDto> Columns, string? ActiveCol);

public sealed record MasterColumnDto(
    string Name, string Label, string Type, bool Required, int MaxLen, bool Editable, bool InList);
