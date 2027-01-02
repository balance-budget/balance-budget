namespace Balance.Services.Contracts;

public sealed record ImportOutput(int Imported, int SkippedAsDuplicate);
