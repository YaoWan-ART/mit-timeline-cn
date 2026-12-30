using System;

namespace MitTimelineCN;

public sealed record MitigationSkill(
    uint ActionId,
    string Name,
    uint IconId,
    uint JobId,
    MitigationTag Tags,
    float CooldownSeconds,
    float DurationSeconds,
    string Note,
    string[] Aliases,
    int Charges = 1,
    int Level = 1,
    int CooldownGroup = 0,
    bool CanUseOnSelf = false,
    bool CanUseOnAlly = false);
