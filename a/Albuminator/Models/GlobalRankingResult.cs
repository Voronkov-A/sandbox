namespace Albuminator.Models;

public sealed record RankedAlbumItem(string Id, string PictureId, string[] PictureIds, int TournamentRank, int VarietyRank);
public sealed record GlobalRankingResult(string Status, int Rounds, string StopReason, RankedAlbumItem[] Items);
