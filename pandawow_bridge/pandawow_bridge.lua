local ADDON_NAME = ...
local SCHEMA_VERSION = 1
local SCAN_FRAME_BUDGET_MS = 1.5
local frame = CreateFrame("Frame")
local dirty = false
local bankOpen = false
local lastBank = nil
local lastBankCapturedAt = nil
local guildBankOpen = false
local guildBankQueryTab = nil
local guildBankQueryLogTab = nil
local lastGuildBank = nil
local lastGuildBankCapturedAt = nil
local lastGuild = nil
local lastInventory = nil
local lastFriends = nil
local lastIgnores = nil
local lastTotalTimePlayed = nil
local lastLevelTimePlayed = nil
local friendsResponsePending = false
local guildRosterResponsePending = false
local guildEventResponsePending = false
local guildRefreshDelay = nil
local guildScanTask = nil
local personalBankScanDelay = nil
local personalBankScanTask = nil
local guildBankScanTask = nil
local lastQuests = nil
local lastReputations = nil
local lastCalendarEvents = nil
local lastCalendarCapturedAt = nil
local calendarRescanDelay = nil
local chatEvents = {}
local chatEventSequence = 0
local chatSessionSequence = 0
local chatGroupSession = nil
local chatRaidSession = nil
local chatInstanceSession = nil
local encounteredCharacters = {}
local pvpEvents = {}
local pvpFirstAttacks = {}
local pvpLastAttacker = nil
local pvpDeathRecorded = false
local pvpEventSequence = 0
local pvpSessionId = tostring(time()) .. "-" .. tostring(math.floor((GetTime() or 0) * 1000))
local sessionInitialized = false
local suppressQuestEventsUntil = 0
local snapshotSaveDelay = nil
local itemTooltip = CreateFrame("GameTooltip", "PandaWOWBridgeItemTooltip", UIParent, "GameTooltipTemplate")
itemTooltip:SetOwner(UIParent, "ANCHOR_NONE")

local function BridgeTimestamp()
    local clock = date and date("%H:%M:%S") or "?"
    local uptime = GetTime and string.format("%.3f", GetTime()) or "?"
    return clock .. " +" .. uptime
end

local function BridgeDebug(block, message)
    if PandaWOWBridgeDebug ~= true then
        return
    end
    local line = "|cff66ccff[PandaWOW Bridge debug]|r "
        .. BridgeTimestamp() .. " |cffffff00" .. tostring(block) .. "|r"
    if message and message ~= "" then
        line = line .. " - " .. tostring(message)
    end
    if DEFAULT_CHAT_FRAME and DEFAULT_CHAT_FRAME.AddMessage then
        DEFAULT_CHAT_FRAME:AddMessage(line)
    elseif print then
        print(line)
    end
end

local function MarkDirty(block, message)
    dirty = true
    if not snapshotSaveDelay then
        snapshotSaveDelay = 1.0
    end
    BridgeDebug(block or "dirty", message or "snapshot queued")
end

local function ProfileMilliseconds()
    if debugprofilestop then return debugprofilestop() end
    return (GetTime and GetTime() or 0) * 1000
end

local function PlayerRealmName()
    return GetRealmName and GetRealmName() or ""
end

local function PlayerGuid()
    return UnitGUID and UnitGUID("player") or nil
end

local function NormalizeChatPlayerName(name)
    if type(name) ~= "string" or name == "" then return nil end
    return name:gsub("|Hplayer:([^|]+)|h%[[^%]]+%]|h", "%1")
end

local function SplitPlayerRealm(name, fallbackRealm)
    name = NormalizeChatPlayerName(name)
    if type(name) ~= "string" or name == "" then return nil, fallbackRealm end
    local playerName, realm = name:match("^([^-]+)%-(.+)$")
    return playerName or name, realm or fallbackRealm
end

local function EncounterKey(realm, name)
    if type(name) ~= "string" or name == "" then return nil end
    return string.lower(tostring(realm or "")) .. "|" .. string.lower(name)
end

local function UpsertEncounteredCharacter(source, name, realm, data)
    local shortName, resolvedRealm = SplitPlayerRealm(name, realm or PlayerRealmName())
    if not shortName or shortName == "" then return end
    local key = EncounterKey(resolvedRealm, shortName)
    if not key then return end

    local now = time()
    local entry = encounteredCharacters[key] or {
        name = shortName,
        realm = resolvedRealm,
        firstSeenAt = now,
        sources = {}
    }
    entry.name = shortName
    entry.realm = resolvedRealm
    entry.lastSeenAt = now
    entry.sources[source or "unknown"] = now

    data = type(data) == "table" and data or {}
    for field, value in pairs(data) do
        if value ~= nil and value ~= "" then
            entry[field] = value
        end
    end

    encounteredCharacters[key] = entry
end

local function UpsertUnitEncounter(source, unit)
    if not UnitExists or not UnitExists(unit) then return end
    local name, realm = UnitName(unit)
    if not name then return end
    local className, classToken = UnitClass(unit)
    local raceName, raceToken = UnitRace(unit)
    UpsertEncounteredCharacter(source, name, realm or PlayerRealmName(), {
        guid = UnitGUID and UnitGUID(unit) or nil,
        className = className,
        classToken = classToken,
        raceName = raceName,
        raceToken = raceToken,
        sex = UnitSex and UnitSex(unit) or nil,
        level = UnitLevel and UnitLevel(unit) or nil,
        online = true
    })
end

local function ScanGroupEncounters()
    UpsertUnitEncounter("group", "player")
    if GetNumRaidMembers and (GetNumRaidMembers() or 0) > 0 then
        for index = 1, GetNumRaidMembers() do
            UpsertUnitEncounter("raid", "raid" .. tostring(index))
        end
        return
    end
    if GetNumPartyMembers then
        for index = 1, GetNumPartyMembers() do
            UpsertUnitEncounter("party", "party" .. tostring(index))
        end
    end
end

local function GetGroupSize()
    if GetNumGroupMembers then return GetNumGroupMembers() or 0 end
    if GetNumRaidMembers then
        local raid = GetNumRaidMembers() or 0
        if raid > 0 then return raid end
    end
    if GetNumPartyMembers then return (GetNumPartyMembers() or 0) + 1 end
    return 0
end

local function GetChatInstanceInfo()
    local name, instanceType, difficultyIndex, difficultyName, maxPlayers
    if GetInstanceInfo then
        name, instanceType, difficultyIndex, difficultyName, maxPlayers = GetInstanceInfo()
    end
    return {
        name = name,
        instanceType = instanceType,
        difficultyIndex = difficultyIndex,
        difficultyName = difficultyName,
        maxPlayers = maxPlayers
    }
end

local function CreateChatSession(kind, fallbackName)
    chatSessionSequence = chatSessionSequence + 1
    local instance = GetChatInstanceInfo()
    local now = time()
    return {
        sessionId = "chat-" .. tostring(kind) .. "-" .. tostring(now)
            .. "-" .. tostring(chatSessionSequence),
        kind = kind,
        startedAt = now,
        ownerGuid = PlayerGuid(),
        ownerName = UnitName and UnitName("player") or nil,
        ownerRealm = PlayerRealmName(),
        name = instance.name or fallbackName or kind,
        instanceName = instance.name,
        instanceType = instance.instanceType,
        difficultyName = instance.difficultyName,
        groupSize = GetGroupSize()
    }
end

local function EnsureChatSession(kind)
    if kind == "raid" then
        if not chatRaidSession then chatRaidSession = CreateChatSession("raid", "Raid") end
        return chatRaidSession
    elseif kind == "instance" then
        if not chatInstanceSession then chatInstanceSession = CreateChatSession("instance", "Instance") end
        return chatInstanceSession
    elseif kind == "party" then
        if not chatGroupSession then chatGroupSession = CreateChatSession("party", "Party") end
        return chatGroupSession
    end
    return nil
end

local function ResetChatSessions()
    chatGroupSession = nil
    chatRaidSession = nil
    chatInstanceSession = nil
end

local function LoadChatQueue()
    chatEvents = {}
    if type(PandaWOWBridgePayload) ~= "table" then return end
    if type(PandaWOWBridgePayload.chatEvents) == "table" then
        chatEvents = PandaWOWBridgePayload.chatEvents
    end
end

local function LoadEncounteredCharacters()
    encounteredCharacters = {}
    if type(PandaWOWBridgePayload) ~= "table"
        or type(PandaWOWBridgePayload.encounteredCharacters) ~= "table" then
        return
    end
    for _, entry in ipairs(PandaWOWBridgePayload.encounteredCharacters) do
        if type(entry) == "table" then
            local key = EncounterKey(entry.realm, entry.name)
            if key then encounteredCharacters[key] = entry end
        end
    end
end

local function EncounteredCharactersList()
    local result = {}
    for _, entry in pairs(encounteredCharacters) do
        result[#result + 1] = entry
    end
    return result
end

local function RecordChatMessage(kind, message, sender, channelName, senderGuid)
    if type(message) ~= "string" or message == "" then return end
    chatEventSequence = chatEventSequence + 1
    local now = time()
    local session = EnsureChatSession(kind)
    local senderName = NormalizeChatPlayerName(sender)
    local _, senderClassToken, _, _, _, senderNameFromGuid, senderRealmFromGuid
    if senderGuid and GetPlayerInfoByGUID then
        _, senderClassToken, _, _, _, senderNameFromGuid, senderRealmFromGuid =
            GetPlayerInfoByGUID(senderGuid)
    end
    if senderName then
        UpsertEncounteredCharacter("chat", senderName, senderRealmFromGuid or PlayerRealmName(), {
            guid = senderGuid,
            classToken = senderClassToken
        })
    end
    chatEvents[#chatEvents + 1] = {
        eventId = "chat-" .. tostring(now) .. "-" .. tostring(chatEventSequence),
        kind = kind,
        occurredAt = now,
        ownerGuid = PlayerGuid(),
        ownerName = UnitName and UnitName("player") or nil,
        ownerRealm = PlayerRealmName(),
        sender = senderName,
        senderGuid = senderGuid,
        senderClassToken = senderClassToken,
        message = message,
        channelName = channelName,
        sessionId = session and session.sessionId or nil,
        sessionKind = session and session.kind or nil,
        sessionName = session and session.name or nil,
        sessionStartedAt = session and session.startedAt or nil,
        instanceName = session and session.instanceName or nil,
        instanceType = session and session.instanceType or nil,
        difficultyName = session and session.difficultyName or nil,
        groupSize = session and session.groupSize or nil
    }
    MarkDirty("chat", "message queued, kind=" .. tostring(kind))
end

local function HandleChatEvent(event, ...)
    local message, sender, _, channelName = ...
    local senderGuid = select(12, ...)
    if event == "CHAT_MSG_CHANNEL" then
        local lower = string.lower(tostring(channelName or ""))
        if lower == "world" or lower == "world_ru" then
            RecordChatMessage("world", message, sender, channelName, senderGuid)
        end
    elseif event == "CHAT_MSG_WHISPER" or event == "CHAT_MSG_WHISPER_INFORM" then
        RecordChatMessage("whisper", message, sender, channelName, senderGuid)
    elseif event == "CHAT_MSG_GUILD" then
        local guildName = GetGuildInfo and GetGuildInfo("player") or nil
        RecordChatMessage("guild", message, sender, guildName or "Guild", senderGuid)
    elseif event == "CHAT_MSG_OFFICER" then
        local guildName = GetGuildInfo and GetGuildInfo("player") or nil
        RecordChatMessage("officer", message, sender, guildName or "Officer", senderGuid)
    elseif event == "CHAT_MSG_SAY" then
        RecordChatMessage("say", message, sender, "Say", senderGuid)
    elseif event == "CHAT_MSG_YELL" then
        RecordChatMessage("yell", message, sender, "Yell", senderGuid)
    elseif event == "CHAT_MSG_PARTY" or event == "CHAT_MSG_PARTY_LEADER" then
        RecordChatMessage("party", message, sender, channelName, senderGuid)
    elseif event == "CHAT_MSG_RAID" or event == "CHAT_MSG_RAID_LEADER"
        or event == "CHAT_MSG_RAID_WARNING" then
        RecordChatMessage("raid", message, sender, channelName, senderGuid)
    elseif event == "CHAT_MSG_INSTANCE_CHAT"
        or event == "CHAT_MSG_INSTANCE_CHAT_LEADER" then
        RecordChatMessage("instance", message, sender, channelName, senderGuid)
    end
end

-- MoP item link upgrade ID -> current rank, maximum rank, ilvl increase.
-- GetItemInfo returns the base item level and does not include this increase.
local itemUpgrades = {
    [1] = { 1, 1, 8 },
    [373] = { 1, 3, 4 }, [374] = { 2, 3, 8 },
    [375] = { 1, 3, 4 }, [376] = { 2, 3, 4 }, [377] = { 3, 3, 4 },
    [378] = { 0, 0, 7 },
    [379] = { 1, 2, 4 }, [380] = { 2, 2, 4 },
    [445] = { 0, 2, 0 }, [446] = { 1, 2, 4 }, [447] = { 2, 2, 8 },
    [451] = { 0, 1, 0 }, [452] = { 1, 1, 8 },
    [453] = { 0, 2, 0 }, [454] = { 1, 2, 4 }, [455] = { 2, 2, 8 },
    [456] = { 0, 1, 0 }, [457] = { 1, 1, 8 },
    [458] = { 0, 4, 0 }, [459] = { 1, 4, 4 }, [460] = { 2, 4, 8 },
    [461] = { 3, 4, 12 }, [462] = { 4, 4, 16 },
    [465] = { 0, 2, 0 }, [466] = { 1, 2, 4 }, [467] = { 2, 2, 8 },
    [468] = { 0, 4, 0 }, [469] = { 1, 4, 4 }, [470] = { 2, 4, 8 },
    [471] = { 3, 4, 12 }, [472] = { 4, 4, 16 },
    [491] = { 0, 4, 0 }, [492] = { 1, 4, 4 }, [493] = { 2, 4, 8 },
    [494] = { 0, 6, 0 }, [495] = { 1, 6, 4 }, [496] = { 2, 6, 8 },
    [497] = { 3, 6, 12 }, [498] = { 4, 6, 16 },
    [503] = { 3, 3, 1 }, [504] = { 3, 4, 12 }, [505] = { 4, 4, 16 },
    [506] = { 5, 6, 20 }, [507] = { 6, 6, 24 },
    [529] = { 0, 2, 0 }, [530] = { 1, 2, 5 }, [531] = { 2, 2, 10 },
    [535] = { 1, 3, 15 }, [536] = { 2, 3, 30 },
    [537] = { 3, 3, 45 }, [538] = { 0, 3, 0 }
}

local function SplitItemString(value)
    local result = {}
    if not value then return result end
    local start = 1
    while true do
        local separator = value:find(":", start, true)
        if not separator then
            result[#result + 1] = value:sub(start)
            break
        end
        result[#result + 1] = value:sub(start, separator - 1)
        start = separator + 1
    end
    return result
end

local function ScanItemTooltip(link)
    local lines = {}
    itemTooltip:ClearLines()
    local success = pcall(itemTooltip.SetHyperlink, itemTooltip, link)
    if not success then
        itemTooltip:Hide()
        return lines
    end
    itemTooltip:Show()
    for index = 1, itemTooltip:NumLines() do
        local left = _G[itemTooltip:GetName() .. "TextLeft" .. index]
        local right = _G[itemTooltip:GetName() .. "TextRight" .. index]
        local leftText = left and left:GetText()
        local rightText = right and right:GetText()
        if leftText and leftText ~= "" then lines[#lines + 1] = leftText end
        if rightText and rightText ~= "" then lines[#lines + 1] = rightText end
    end
    itemTooltip:Hide()
    return lines
end

local function TooltipDifference(source, baseline)
    local counts = {}
    for _, line in ipairs(baseline or {}) do
        counts[line] = (counts[line] or 0) + 1
    end
    local result = {}
    for _, line in ipairs(source or {}) do
        if (counts[line] or 0) > 0 then
            counts[line] = counts[line] - 1
        else
            result[#result + 1] = line
        end
    end
    return result
end

local function TooltipWithoutFields(fields, indexes)
    local copy = {}
    for index, value in ipairs(fields) do copy[index] = value end
    for _, index in ipairs(indexes) do copy[index] = "0" end
    return ScanItemTooltip(table.concat(copy, ":"))
end

local function ScanGemNames(link)
    local result = {}
    if not GetItemGem then return result end
    for index = 1, 4 do
        local name, gemLink = GetItemGem(link, index)
        if name or gemLink then
            result[#result + 1] = {
                socket = index,
                name = name,
                link = gemLink
            }
        end
    end
    return result
end

local ITEM_STAT_KEYS = {
    "ITEM_MOD_SPIRIT_SHORT",
    "ITEM_MOD_DODGE_RATING_SHORT",
    "ITEM_MOD_PARRY_RATING_SHORT",
    "ITEM_MOD_HIT_RATING_SHORT",
    "ITEM_MOD_CRIT_RATING_SHORT",
    "ITEM_MOD_HASTE_RATING_SHORT",
    "ITEM_MOD_EXPERTISE_RATING_SHORT",
    "ITEM_MOD_MASTERY_RATING_SHORT",
}

local function ScanItemStats(link)
    local result = { 0, 0, 0, 0, 0, 0, 0, 0 }
    if not link or not GetItemStats then return result end
    local stats = GetItemStats(link)
    if type(stats) ~= "table" then return result end
    for index, key in ipairs(ITEM_STAT_KEYS) do
        result[index] = tonumber(stats[key]) or 0
    end
    return result
end

local function ScanUpgradeLevel(lines)
    for _, line in ipairs(lines or {}) do
        local current, maximum = line:match("(%d+)%s*/%s*(%d+)")
        current, maximum = tonumber(current), tonumber(maximum)
        -- Item upgrades in MoP use a small rank such as 1/2 or 4/4.
        -- This excludes durability values such as 100/100.
        if current and maximum and maximum > 0 and maximum <= 8 and current <= maximum then
            return current, maximum
        end
    end
    return 0, 0
end

local function ItemRecord(link, count, bag, slot, includeTooltip, equipSlot)
    if not link then return nil end
    if includeTooltip == nil then includeTooltip = true end
    local itemString = link:match("|H(item:[^|]+)|h") or link:match("^(item:.+)$")
    local fields = SplitItemString(itemString)
    local name, _, quality, itemLevel, requiredLevel, itemType, itemSubType,
        stackCount, equipLocation, texture, vendorPrice = GetItemInfo(link)
    local enchantId = tonumber(fields[3]) or 0
    local reforgeId = tonumber(fields[11]) or 0
    local upgradeId = tonumber(fields[12]) or 0
    local tooltipLines = includeTooltip and ScanItemTooltip(link) or {}
    local upgrade = itemUpgrades[upgradeId]
    local upgradeLevel = upgrade and upgrade[1] or 0
    local maxUpgradeLevel = upgrade and upgrade[2] or 0
    local itemLevelIncrease = upgrade and upgrade[3] or 0
    if not upgrade and includeTooltip then
        upgradeLevel, maxUpgradeLevel = ScanUpgradeLevel(tooltipLines)
        itemLevelIncrease = upgradeLevel * 4
    end
    local enchantLines = includeTooltip and enchantId > 0
        and TooltipDifference(tooltipLines, TooltipWithoutFields(fields, { 3 }))
        or {}
    local reforgeLines = includeTooltip and reforgeId > 0
        and TooltipDifference(tooltipLines, TooltipWithoutFields(fields, { 11 }))
        or {}
    local upgradeLines = includeTooltip and upgradeId > 0
        and TooltipDifference(tooltipLines, TooltipWithoutFields(fields, { 12 }))
        or {}
    local itemId = tonumber(fields[2]) or 0
    if (not texture or texture == "") and itemId > 0 then
        if GetItemIcon then
            texture = GetItemIcon(itemId)
        end
        if (not texture or texture == "") and GetItemInfo then
            local infoTexture = select(10, GetItemInfo(itemId))
            if infoTexture and infoTexture ~= "" then
                texture = infoTexture
            end
        end
    end
    return {
        bag = bag,
        slot = slot,
        equipSlot = equipSlot,
        itemStats = ScanItemStats(link),
        itemId = itemId,
        enchantId = enchantId,
        gemIds = {
            tonumber(fields[4]) or 0, tonumber(fields[5]) or 0,
            tonumber(fields[6]) or 0, tonumber(fields[7]) or 0
        },
        suffixId = tonumber(fields[8]) or 0,
        uniqueId = fields[9],
        linkLevel = tonumber(fields[10]) or 0,
        reforgeId = reforgeId,
        upgradeId = upgradeId,
        upgradeLevel = upgradeLevel,
        maxUpgradeLevel = maxUpgradeLevel,
        itemLevelIncrease = itemLevelIncrease,
        baseItemLevel = itemLevel,
        gemNames = ScanGemNames(link),
        tooltipLines = tooltipLines,
        enchantLines = enchantLines,
        reforgeLines = reforgeLines,
        upgradeLines = upgradeLines,
        link = link,
        name = name,
        quality = quality,
        itemLevel = itemLevel and (itemLevel + itemLevelIncrease) or nil,
        requiredLevel = requiredLevel,
        itemType = itemType,
        itemSubType = itemSubType,
        stackCount = stackCount,
        equipLocation = equipLocation,
        texture = texture,
        vendorPrice = vendorPrice,
        count = count or 1
    }
end

local function ScanEquipment()
    local result = {}
    for slot = 1, 19 do
        local link = GetInventoryItemLink("player", slot)
        local item = ItemRecord(link, 1, nil, slot, true, slot)
        if item then
            local current, maximum = GetInventoryItemDurability(slot)
            item.durability = current
            item.maxDurability = maximum
            result[#result + 1] = item
        end
    end
    return result
end

local function ScanContainers(firstBag, lastBag)
    local result = {}
    for bag = firstBag, lastBag do
        local slots = GetContainerNumSlots(bag) or 0
        for slot = 1, slots do
            local _, count, _, _, _, _, link = GetContainerItemInfo(bag, slot)
            link = link or GetContainerItemLink(bag, slot)
            local item = ItemRecord(link, count, bag, slot)
            if item then result[#result + 1] = item end
        end
    end
    return result
end

local function ScanTalents()
    local result = {}
    local group = GetActiveSpecGroup and GetActiveSpecGroup() or 1
    -- MoP 5.4.8 uses talent index 1..18:
    -- GetTalentInfo(talentIndex, isInspect, inspectUnit, talentGroup).
    for talentIndex = 1, 18 do
        local values = { pcall(
            GetTalentInfo,
            talentIndex,
            false,
            nil,
            group
        ) }
        local name, texture, selected, available, spellId, unknown,
            tier, column
        if values[1] then
            name, texture, selected, available, spellId, unknown,
                tier, column = unpack(values, 2)
        end
        if name or spellId then
            result[#result + 1] = {
                index = talentIndex,
                tier = tonumber(tier) or math.floor((talentIndex - 1) / 3) + 1,
                column = tonumber(column) or ((talentIndex - 1) % 3) + 1,
                group = group,
                name = name,
                texture = texture,
                selected = selected == true or selected == 1,
                available = available == true or available == 1,
                spellId = spellId,
                unknown = unknown
            }
        end
    end
    return result
end

local function ScanGlyphs()
    local result = {}
    local group = GetActiveSpecGroup and GetActiveSpecGroup() or 1
    for socket = 1, 6 do
        local enabled, glyphType, tooltipIndex, spellId, icon =
            GetGlyphSocketInfo(socket, group)
        local name = spellId and GetSpellInfo(spellId) or nil
        result[#result + 1] = {
            socket = socket, group = group, enabled = enabled == true,
            glyphType = glyphType, tooltipIndex = tooltipIndex,
            spellId = spellId, name = name, icon = icon
        }
    end
    return result
end

local function ScanFriends()
    local result = {}
    for index = 1, (GetNumFriends() or 0) do
        local name, level, class, area, connected, status, note =
            GetFriendInfo(index)
        if name then
            result[#result + 1] = {
                name = name, level = level, class = class, area = area,
                connected = connected == true, status = status, note = note
            }
        end
    end
    return result
end

local function ScanIgnores()
    local result = {}
    for index = 1, (GetNumIgnores() or 0) do
        local name = GetIgnoreName(index)
        if name then result[#result + 1] = { name = name } end
    end
    return result
end

local function ScanProfessions()
    local result = {}
    if not GetProfessions or not GetProfessionInfo then return result end
    local professionIndexes = { GetProfessions() }
    for slot, professionIndex in ipairs(professionIndexes) do
        if professionIndex then
            local name, icon, skillLevel, maxSkillLevel, numAbilities,
                spellOffset, skillLine, rankModifier, specializationIndex,
                specializationOffset = GetProfessionInfo(professionIndex)
            if name then
                result[#result + 1] = {
                    slot = slot,
                    index = professionIndex,
                    name = name,
                    icon = icon,
                    skillLevel = skillLevel,
                    maxSkillLevel = maxSkillLevel,
                    numAbilities = numAbilities,
                    spellOffset = spellOffset,
                    skillLine = skillLine,
                    rankModifier = rankModifier,
                    specializationIndex = specializationIndex,
                    specializationOffset = specializationOffset
                }
            end
        end
    end
    return result
end

local function GuildEventKey(eventType, player1, player2, rank, years, months, days, hours)
    return table.concat({
        eventType or "",
        player1 or "",
        player2 or "",
        rank or "",
        tostring(years or 0),
        tostring(months or 0),
        tostring(days or 0),
        tostring(hours or 0)
    }, "\031")
end

local function ScanGuildEvents()
    local result = {}
    if not GetNumGuildEvents or not GetGuildEventInfo then return result end
    local count = GetNumGuildEvents() or 0
    for index = 1, count do
        local eventType, player1, player2, rank, years, months, days, hours =
            GetGuildEventInfo(index)
        if eventType then
            result[#result + 1] = {
                eventType = eventType,
                player1 = player1,
                player2 = player2,
                rank = rank,
                yearsAgo = years,
                monthsAgo = months,
                daysAgo = days,
                hoursAgo = hours,
                eventKey = GuildEventKey(
                    eventType, player1, player2, rank,
                    years, months, days, hours),
                capturedAt = time()
            }
        end
    end
    return result
end

local function BankEventKey(kind, transactionType, playerName, tab, itemLink,
    count, amountCopper, tab1, tab2, years, months, days, hours)
    return table.concat({
        kind or "",
        transactionType or "",
        playerName or "",
        tostring(tab or 0),
        itemLink or "",
        tostring(count or 0),
        tostring(amountCopper or 0),
        tostring(tab1 or 0),
        tostring(tab2 or 0),
        tostring(years or 0),
        tostring(months or 0),
        tostring(days or 0),
        tostring(hours or 0)
    }, "\031")
end

local function ScanGuildBankEvents()
    local result = {}
    if not GetNumGuildBankTabs then return result end
    local tabCount = GetNumGuildBankTabs() or 0
    if GetNumGuildBankTransactions and GetGuildBankTransaction then
        for tab = 1, tabCount do
            local txnCount = GetNumGuildBankTransactions(tab) or 0
            for index = 1, txnCount do
                local txnType, name, itemLink, itemCount, tab1, tab2,
                    years, months, days, hours =
                    GetGuildBankTransaction(tab, index)
                if txnType then
                    result[#result + 1] = {
                        kind = "item",
                        transactionType = txnType,
                        playerName = name,
                        tab = tab,
                        tab1 = tab1,
                        tab2 = tab2,
                        itemLink = itemLink,
                        count = itemCount,
                        yearsAgo = years,
                        monthsAgo = months,
                        daysAgo = days,
                        hoursAgo = hours,
                        eventKey = BankEventKey(
                            "item", txnType, name, tab, itemLink, itemCount,
                            nil, tab1, tab2, years, months, days, hours),
                        capturedAt = time()
                    }
                end
            end
        end
    end
    if GetNumGuildBankMoneyTransactions and GetGuildBankMoneyTransaction then
        local moneyCount = GetNumGuildBankMoneyTransactions() or 0
        for index = 1, moneyCount do
            local txnType, name, amount, years, months, days, hours =
                GetGuildBankMoneyTransaction(index)
            if txnType and txnType ~= "depositSummary" then
                result[#result + 1] = {
                    kind = "money",
                    transactionType = txnType,
                    playerName = name,
                    amountCopper = amount,
                    yearsAgo = years,
                    monthsAgo = months,
                    daysAgo = days,
                    hoursAgo = hours,
                    eventKey = BankEventKey(
                        "money", txnType, name, nil, nil, nil,
                        amount, nil, nil, years, months, days, hours),
                    capturedAt = time()
                }
            end
        end
    end
    return result
end

local function ScanGuild()
    local guildName, guildRankName, guildRankIndex = GetGuildInfo("player")
    if not guildName then return nil end

    local ranks = {}
    if GuildControlGetNumRanks and GuildControlGetRankName then
        local rankCount = GuildControlGetNumRanks() or 0
        for index = 1, rankCount do
            local rankName = GuildControlGetRankName(index)
            if rankName then
                local flags = {}
                if GuildControlGetRankFlags then
                    flags = { GuildControlGetRankFlags(index) }
                end
                ranks[#ranks + 1] = {
                    index = index - 1,
                    name = rankName,
                    flags = flags
                }
            end
        end
    end

    local members = {}
    local totalMembers, onlineMembers, onlineAndMobileMembers =
        GetNumGuildMembers and GetNumGuildMembers() or 0, 0, 0
    if GetNumGuildMembers then
        totalMembers, onlineMembers, onlineAndMobileMembers = GetNumGuildMembers()
    end
    for index = 1, (totalMembers or 0) do
        local values = { GetGuildRosterInfo(index) }
        local name, rank, rankIndex, level, class, zone, note, officerNote,
            online, status, classToken, achievementPoints, achievementRank,
            isMobile, canSoR, reputationStanding, guid = unpack(values)
        if name then
            local yearsOffline, monthsOffline, daysOffline, hoursOffline
            if GetGuildRosterLastOnline then
                yearsOffline, monthsOffline, daysOffline, hoursOffline =
                    GetGuildRosterLastOnline(index)
            end
            members[#members + 1] = {
                rosterIndex = index,
                name = name,
                rank = rank,
                rankIndex = rankIndex,
                level = level,
                class = class,
                classToken = classToken,
                zone = zone,
                note = note,
                officerNote = officerNote,
                online = online == true or online == 1,
                status = status,
                achievementPoints = achievementPoints,
                achievementRank = achievementRank,
                isMobile = isMobile == true or isMobile == 1,
                canSoR = canSoR == true or canSoR == 1,
                reputationStanding = reputationStanding,
                guid = guid,
                yearsOffline = yearsOffline,
                monthsOffline = monthsOffline,
                daysOffline = daysOffline,
                hoursOffline = hoursOffline
            }
            UpsertEncounteredCharacter("guild", name, PlayerRealmName(), {
                guid = guid,
                guildName = guildName,
                guildRankName = rank,
                guildRankIndex = rankIndex,
                level = level,
                className = class,
                classToken = classToken,
                zone = zone,
                note = note,
                officerNote = officerNote,
                online = online == true or online == 1
            })
        end
    end

    local currentName = UnitName("player")
    local currentProfessions = ScanProfessions()
    for _, member in ipairs(members) do
        local shortName = member.name and member.name:match("^([^-]+)") or member.name
        if shortName == currentName then
            member.professions = currentProfessions
            break
        end
    end

    return {
        capturedAt = time(),
        name = guildName,
        realm = GetRealmName(),
        playerRank = guildRankName,
        playerRankIndex = guildRankIndex,
        motd = GetGuildRosterMOTD and GetGuildRosterMOTD() or nil,
        info = GetGuildInfoText and GetGuildInfoText() or nil,
        totalMembers = totalMembers,
        onlineMembers = onlineMembers,
        onlineAndMobileMembers = onlineAndMobileMembers,
        ranks = ranks,
        members = members,
        events = ScanGuildEvents()
    }
end

local function BeginGuildScan()
    local guildName, guildRankName, guildRankIndex = GetGuildInfo("player")
    if not guildName then
        guildScanTask = nil
        lastGuild = nil
        MarkDirty("guild-scan", "no guild, cached guild snapshot cleared")
        return
    end
    BridgeDebug("guild-scan", "started for " .. tostring(guildName))

    local ranks = {}
    if GuildControlGetNumRanks and GuildControlGetRankName then
        local rankCount = GuildControlGetNumRanks() or 0
        for index = 1, rankCount do
            local rankName = GuildControlGetRankName(index)
            if rankName then
                local flags = {}
                if GuildControlGetRankFlags then
                    flags = { GuildControlGetRankFlags(index) }
                end
                ranks[#ranks + 1] = {
                    index = index - 1,
                    name = rankName,
                    flags = flags
                }
            end
        end
    end

    local totalMembers, onlineMembers, onlineAndMobileMembers =
        GetNumGuildMembers and GetNumGuildMembers() or 0, 0, 0
    if GetNumGuildMembers then
        totalMembers, onlineMembers, onlineAndMobileMembers = GetNumGuildMembers()
    end
    guildScanTask = {
        index = 1,
        total = totalMembers or 0,
        nextAt = 0,
        currentName = UnitName("player"),
        currentProfessions = ScanProfessions(),
        snapshot = {
            capturedAt = time(),
            name = guildName,
            realm = GetRealmName(),
            playerRank = guildRankName,
            playerRankIndex = guildRankIndex,
            motd = GetGuildRosterMOTD and GetGuildRosterMOTD() or nil,
            info = GetGuildInfoText and GetGuildInfoText() or nil,
            totalMembers = totalMembers,
            onlineMembers = onlineMembers,
            onlineAndMobileMembers = onlineAndMobileMembers,
            ranks = ranks,
            members = {},
            events = {}
        }
    }
end

local function ProcessGuildScan()
    local task = guildScanTask
    if not task then return end
    local startedAt = ProfileMilliseconds()
    local processed = 0
    while task.index <= task.total
        and processed < 25
        and ProfileMilliseconds() - startedAt < SCAN_FRAME_BUDGET_MS do
        local index = task.index
        local values = { GetGuildRosterInfo(index) }
        local name, rank, rankIndex, level, class, zone, note, officerNote,
            online, status, classToken, achievementPoints, achievementRank,
            isMobile, canSoR, reputationStanding, guid = unpack(values)
        if name then
            local yearsOffline, monthsOffline, daysOffline, hoursOffline
            if GetGuildRosterLastOnline then
                yearsOffline, monthsOffline, daysOffline, hoursOffline =
                    GetGuildRosterLastOnline(index)
            end
            local member = {
                rosterIndex = index,
                name = name,
                rank = rank,
                rankIndex = rankIndex,
                level = level,
                class = class,
                classToken = classToken,
                zone = zone,
                note = note,
                officerNote = officerNote,
                online = online == true or online == 1,
                status = status,
                achievementPoints = achievementPoints,
                achievementRank = achievementRank,
                isMobile = isMobile == true or isMobile == 1,
                canSoR = canSoR == true or canSoR == 1,
                reputationStanding = reputationStanding,
                guid = guid,
                yearsOffline = yearsOffline,
                monthsOffline = monthsOffline,
                daysOffline = daysOffline,
                hoursOffline = hoursOffline
            }
            local shortName = name:match("^([^-]+)") or name
            if shortName == task.currentName then
                member.professions = task.currentProfessions
            end
            task.snapshot.members[#task.snapshot.members + 1] = member
            UpsertEncounteredCharacter("guild", name, PlayerRealmName(), {
                guid = guid,
                guildName = task.snapshot.name,
                guildRankName = rank,
                guildRankIndex = rankIndex,
                level = level,
                className = class,
                classToken = classToken,
                zone = zone,
                note = note,
                officerNote = officerNote,
                online = online == true or online == 1
            })
        end
        task.index = index + 1
        processed = processed + 1
    end
    if task.index > task.total then
        -- Never replace a complete cached roster with a transient partial
        -- server response.
        if #task.snapshot.members < task.total then
            BridgeDebug(
                "guild-scan",
                "partial roster " .. tostring(#task.snapshot.members)
                    .. "/" .. tostring(task.total) .. ", retry scheduled")
            guildScanTask = nil
            if GuildRoster then
                guildRosterResponsePending = true
                pcall(GuildRoster)
            end
            guildRefreshDelay = 1.0
            return
        end
        task.snapshot.events = ScanGuildEvents()
        task.snapshot.capturedAt = time()
        lastGuild = task.snapshot
        guildScanTask = nil
        MarkDirty(
            "guild-scan",
            "finished, members=" .. tostring(#task.snapshot.members)
                .. ", events=" .. tostring(#task.snapshot.events))
    else
        task.nextAt = 0
    end
end

local function ScanGuildBank()
    local guildName = GetGuildInfo("player")
    if not guildName or not GetNumGuildBankTabs then return nil end
    local result = {
        guildName = guildName,
        realm = GetRealmName(),
        capturedAt = time(),
        money = GetGuildBankMoney and GetGuildBankMoney() or nil,
        tabs = {}
    }
    local tabCount = GetNumGuildBankTabs() or 0
    for tab = 1, tabCount do
        local name, icon, isViewable, canDeposit, numWithdrawals,
            remainingWithdrawals = GetGuildBankTabInfo(tab)
        local tabRecord = {
            index = tab,
            name = name,
            icon = icon,
            isViewable = isViewable == true or isViewable == 1,
            canDeposit = canDeposit == true or canDeposit == 1,
            numWithdrawals = numWithdrawals,
            remainingWithdrawals = remainingWithdrawals,
            items = {}
        }
        if tabRecord.isViewable then
            for slot = 1, 98 do
                local texture, count, locked, _, quality =
                    GetGuildBankItemInfo(tab, slot)
                local link = GetGuildBankItemLink(tab, slot)
                local item = ItemRecord(link, count, tab, slot, false)
                if item then
                    item.texture = item.texture or texture
                    item.quality = item.quality or quality
                    item.locked = locked == true or locked == 1
                    tabRecord.items[#tabRecord.items + 1] = item
                end
            end
        end
        result.tabs[#result.tabs + 1] = tabRecord
    end
    result.events = ScanGuildBankEvents()
    return result
end

local function CaptureGuildBankSnapshot()
    local guildName = GetGuildInfo("player")
    if not guildName or not GetNumGuildBankTabs then return end
    BridgeDebug("guild-bank", "snapshot capture started for " .. tostring(guildName))
    local result = {
        guildName = guildName,
        realm = GetRealmName(),
        capturedAt = time(),
        money = GetGuildBankMoney and GetGuildBankMoney() or nil,
        tabs = {}
    }
    local positions = {}
    local tabCount = GetNumGuildBankTabs() or 0
    for tab = 1, tabCount do
        local name, icon, isViewable, canDeposit, numWithdrawals,
            remainingWithdrawals = GetGuildBankTabInfo(tab)
        local tabRecord = {
            index = tab,
            name = name,
            icon = icon,
            isViewable = isViewable == true or isViewable == 1,
            canDeposit = canDeposit == true or canDeposit == 1,
            numWithdrawals = numWithdrawals,
            remainingWithdrawals = remainingWithdrawals,
            items = {}
        }
        result.tabs[#result.tabs + 1] = tabRecord
        if tabRecord.isViewable then
            for slot = 1, 98 do
                local texture, count, locked, _, quality =
                    GetGuildBankItemInfo(tab, slot)
                local link = GetGuildBankItemLink(tab, slot)
                if link then
                    positions[#positions + 1] = {
                        tab = tab,
                        slot = slot,
                        target = tabRecord.items,
                        texture = texture,
                        count = count,
                        locked = locked,
                        quality = quality,
                        link = link
                    }
                end
            end
        end
    end
    guildBankScanTask = {
        snapshot = result,
        positions = positions,
        index = 1,
        nextAt = 0
    }
    BridgeDebug(
        "guild-bank",
        "queued item scan, tabs=" .. tostring(tabCount)
            .. ", items=" .. tostring(#positions))
end

local function ProcessGuildBankScan()
    local task = guildBankScanTask
    if not task then return end
    while task.index <= #task.positions do
        local position = task.positions[task.index]
        local item = ItemRecord(
            position.link,
            position.count,
            position.tab,
            position.slot,
            false)
        if item then
            item.texture = item.texture or position.texture
            item.quality = item.quality or position.quality
            item.locked = position.locked == true or position.locked == 1
            position.target[#position.target + 1] = item
        end
        task.index = task.index + 1
    end
    task.snapshot.events = ScanGuildBankEvents()
    task.snapshot.capturedAt = time()
    lastGuildBank = task.snapshot
    lastGuildBankCapturedAt = time()
    guildBankScanTask = nil
    MarkDirty(
        "guild-bank",
        "finished, tabs=" .. tostring(#task.snapshot.tabs)
            .. ", events=" .. tostring(#task.snapshot.events))
end

local function BeginPersonalBankScan()
    if not bankOpen then return end
    BridgeDebug("personal-bank", "scan started")
    local positions = {}
    positions[#positions + 1] = { bag = BANK_CONTAINER or -1 }
    for bag = (NUM_BAG_SLOTS or 4) + 1,
        (NUM_BAG_SLOTS or 4) + (NUM_BANKBAGSLOTS or 7) do
        positions[#positions + 1] = { bag = bag }
    end
    local slots = {}
    for _, position in ipairs(positions) do
        local count = GetContainerNumSlots(position.bag) or 0
        for slot = 1, count do
            local _, itemCount, _, _, _, _, link =
                GetContainerItemInfo(position.bag, slot)
            link = link or GetContainerItemLink(position.bag, slot)
            if link then
                slots[#slots + 1] = {
                    bag = position.bag,
                    slot = slot,
                    count = itemCount,
                    link = link
                }
            end
        end
    end
    personalBankScanTask = {
        slots = slots,
        items = {},
        index = 1,
        nextAt = 0
    }
    BridgeDebug("personal-bank", "queued item scan, slots=" .. tostring(#slots))
end

local function ProcessPersonalBankScan()
    local task = personalBankScanTask
    if not task then return end
    local startedAt = ProfileMilliseconds()
    local processed = 0
    while task.index <= #task.slots
        and processed < 8
        and ProfileMilliseconds() - startedAt < SCAN_FRAME_BUDGET_MS do
        local position = task.slots[task.index]
        local item = ItemRecord(
            position.link,
            position.count,
            position.bag,
            position.slot)
        if item then task.items[#task.items + 1] = item end
        task.index = task.index + 1
        processed = processed + 1
    end
    if task.index > #task.slots then
        lastBank = task.items
        lastBankCapturedAt = time()
        personalBankScanTask = nil
        MarkDirty("personal-bank", "finished, items=" .. tostring(#task.items))
    else
        task.nextAt = 0
    end
end

local function BeginGuildBankLogQueries()
    local tabCount = GetNumGuildBankTabs and GetNumGuildBankTabs() or 0
    guildBankQueryLogTab = 1
    BridgeDebug("guild-bank-log", "queries started, tabs=" .. tostring(tabCount))
    if tabCount == 0 then
        CaptureGuildBankSnapshot()
        guildBankQueryLogTab = nil
    end
end

local function ScanQuests()
    local result = {}
    local collapsedHeaders = {}
    -- Expanding and restoring headers can itself emit QUEST_LOG_UPDATE.
    suppressQuestEventsUntil = (GetTime and GetTime() or 0) + 2
    local function IsTrue(value)
        return value == true or (type(value) == "number" and value ~= 0)
    end
    local initialEntries = GetNumQuestLogEntries() or 0
    for index = 1, initialEntries do
        local title, _, _, isHeader, isCollapsed = GetQuestLogTitle(index)
        local header = IsTrue(isHeader)
        local collapsed = IsTrue(isCollapsed)
        if title and header and collapsed then
            collapsedHeaders[title] = (collapsedHeaders[title] or 0) + 1
        end
    end
    -- Collapsed headers hide their quests from the indexed quest log.
    -- Expand them for the snapshot and restore their previous state afterwards.
    if ExpandQuestHeader then pcall(ExpandQuestHeader, 0) end
    local entries = GetNumQuestLogEntries() or 0
    local currentHeader = nil
    for index = 1, entries do
        local title, level, suggestedGroup, isHeader, isCollapsed, isComplete,
            frequency, questId = GetQuestLogTitle(index)
        local header = IsTrue(isHeader)
        if title and header then
            currentHeader = title
        elseif title then
            if not questId or questId == 0 then
                local questLink = GetQuestLink and GetQuestLink(index)
                questId = questLink and tonumber(
                    questLink:match("|Hquest:(%d+)") or questLink:match("quest:(%d+)"))
                    or nil
            end
            local objectives = {}
            local objectiveCount = GetNumQuestLeaderBoards
                and (GetNumQuestLeaderBoards(index) or 0) or 0
            for objectiveIndex = 1, objectiveCount do
                local description, objectiveType, finished =
                    GetQuestLogLeaderBoard(objectiveIndex, index)
                if description then
                    objectives[#objectives + 1] = {
                        description = description,
                        objectiveType = objectiveType,
                        finished = finished == true or finished == 1
                    }
                end
            end
            result[#result + 1] = {
                index = index, questId = questId, title = title, level = level,
                suggestedGroup = suggestedGroup, complete = isComplete,
                frequency = frequency, objectives = objectives,
                header = currentHeader
            }
        end
    end
    if CollapseQuestHeader then
        for index = (GetNumQuestLogEntries() or 0), 1, -1 do
            local title, _, _, isHeader = GetQuestLogTitle(index)
            local remaining = title and collapsedHeaders[title] or 0
            if remaining > 0 and IsTrue(isHeader) then
                pcall(CollapseQuestHeader, index)
                collapsedHeaders[title] = remaining - 1
            end
        end
    end
    return result
end

local function IsTrue(value)
    return value == true or (type(value) == "number" and value ~= 0)
end

local function SafeCall(functionName, ...)
    if type(_G[functionName]) ~= "function" then return nil end
    local values = { pcall(_G[functionName], ...) }
    if not values[1] then return nil end
    return unpack(values, 2)
end

local function CombatRatingPair(ratingId)
    local rating = SafeCall("GetCombatRating", ratingId)
    local chance = SafeCall("GetCombatRatingBonus", ratingId)
    return { rating = rating, chance = chance }
end

local function HitRatingPair(ratingId, modifierFunctionName)
    local pair = CombatRatingPair(ratingId)
    pair.modifier = SafeCall(modifierFunctionName)
    return pair
end

local function PowerTypeName(powerType)
    if powerType == nil then return nil end
    if _G["POWER_TYPE_" .. powerType] then return _G["POWER_TYPE_" .. powerType] end
    local names = {
        [0] = "MANA", [1] = "RAGE", [2] = "FOCUS", [3] = "ENERGY",
        [4] = "COMBO_POINTS", [5] = "RUNES", [6] = "RUNIC_POWER",
        [7] = "SOUL_SHARDS", [8] = "LUNAR_POWER", [9] = "HOLY_POWER"
    }
    return names[powerType]
end

local function ScanStats()
    local primary = {
        strength = select(1, UnitStat("player", 1)),
        agility = select(1, UnitStat("player", 2)),
        stamina = select(1, UnitStat("player", 3)),
        intellect = select(1, UnitStat("player", 4)),
        spirit = select(1, UnitStat("player", 5))
    }
    local powerType = UnitPowerType("player")
    local resources = {
        health = UnitHealth("player"),
        healthMax = UnitHealthMax("player"),
        powerType = powerType,
        powerTypeName = PowerTypeName(powerType),
        power = UnitPower("player", powerType),
        powerMax = UnitPowerMax("player", powerType)
    }
    local baseArmor, effectiveArmor, armor = UnitArmor("player")
    local attackPower = UnitAttackPower("player")
    local rangedAttackPower = UnitRangedAttackPower("player")
    local meleeHaste = SafeCall("GetMeleeHaste")
        or SafeCall("GetCombatRatingBonus", CR_HASTE_MELEE)
    local rangedHaste = SafeCall("GetRangedHaste")
        or SafeCall("GetCombatRatingBonus", CR_HASTE_RANGED)
    local spellHaste = SafeCall("GetSpellHaste")
        or SafeCall("GetCombatRatingBonus", CR_HASTE_SPELL)
    local expertise, offHandExpertise = SafeCall("GetExpertise")
    local pvpPower = SafeCall("GetPvpPowerDamage")
        or SafeCall("GetPvpPower")
        or SafeCall("GetCombatRating", CR_PVP_POWER)
    local pvpResilience = SafeCall("GetPvpResilience")
        or SafeCall("GetCombatRating", CR_RESILIENCE_PLAYER_DAMAGE_TAKEN)
    local manaRegen = SafeCall("GetManaRegen")
    local _, combatRegen = SafeCall("GetPowerRegen")
    local schools = {}
    for school = 2, 7 do
        local bonusDamage = SafeCall("GetSpellBonusDamage", school)
        local schoolName = _G["SCHOOL_STRING_" .. school]
            or _G["SCHOOL_STRING" .. school]
        if bonusDamage or schoolName then
            schools[#schools + 1] = {
                id = school,
                name = schoolName,
                bonusDamage = bonusDamage
            }
        end
    end
    return {
        primary = primary,
        resources = resources,
        armor = {
            armor = armor,
            effectiveArmor = effectiveArmor,
            baseArmor = baseArmor
        },
        attack = {
            attackPower = attackPower,
            rangedAttackPower = rangedAttackPower
        },
        haste = {
            melee = meleeHaste,
            spell = spellHaste,
            ranged = rangedHaste
        },
        crit = {
            melee = SafeCall("GetCritChance"),
            spell = SafeCall("GetSpellCritChance"),
            ranged = SafeCall("GetRangedCritChance")
        },
        mastery = {
            rating = SafeCall("GetMastery"),
            effect = SafeCall("GetMasteryEffect")
        },
        hit = {
            melee = HitRatingPair(CR_HIT_MELEE, "GetHitModifier"),
            spell = HitRatingPair(CR_HIT_SPELL, "GetSpellHitModifier"),
            ranged = CombatRatingPair(CR_HIT_RANGED)
        },
        expertise = {
            main = expertise,
            offHand = offHandExpertise,
            rating = SafeCall("GetCombatRating", CR_EXPERTISE)
        },
        pvp = {
            power = pvpPower,
            resilience = pvpResilience,
            powerHealing = SafeCall("GetPvpPowerHealing")
        },
        defense = {
            dodge = SafeCall("GetDodgeChance"),
            parry = SafeCall("GetParryChance"),
            block = SafeCall("GetBlockChance")
        },
        regen = {
            mana = manaRegen,
            combat = combatRegen
        },
        spellBonus = {
            healing = SafeCall("GetSpellBonusHealing"),
            schools = schools
        }
    }
end

local function CurrencyIdFromIndex(index)
    if GetCurrencyListLink then
        local link = GetCurrencyListLink(index)
        if link then
            local id = tonumber(link:match("currency:(%d+)"))
            if id then return id end
        end
    end
    if GetCurrencyListInfo then
        local _, _, _, _, _, _, _, _, _, _, _, itemID = GetCurrencyListInfo(index)
        if itemID and itemID > 0 then return itemID end
    end
    return nil
end

local function NormalizeCurrencyAmount(value)
    if not value or value <= 0 then return value end
    return math.floor(value / 100)
end

local function ScanCurrencies()
    local result = {}
    if not GetCurrencyListSize or not GetCurrencyListInfo then return result end
    local count = GetCurrencyListSize() or 0
    for index = 1, count do
        local name, isHeader, _, _, isWatched, amount, icon, maximum,
            hasWeeklyLimit, currentWeeklyAmount, _, itemID =
            GetCurrencyListInfo(index)
        if name then
            local normalizedMaximum = maximum and NormalizeCurrencyAmount(maximum)
            local normalizedWeeklyEarned = currentWeeklyAmount
                and NormalizeCurrencyAmount(currentWeeklyAmount) or nil
            local weeklyCap = nil
            if IsTrue(hasWeeklyLimit) and normalizedMaximum and normalizedMaximum > 0 then
                weeklyCap = normalizedMaximum
            end
            result[#result + 1] = {
                id = CurrencyIdFromIndex(index) or itemID,
                name = name,
                count = amount or 0,
                icon = icon,
                weeklyCap = weeklyCap,
                weeklyEarned = normalizedWeeklyEarned,
                totalCap = (normalizedMaximum and normalizedMaximum > 0
                    and not IsTrue(hasWeeklyLimit)) and normalizedMaximum or nil,
                isHeader = IsTrue(isHeader),
                isWatched = IsTrue(isWatched)
            }
        end
    end
    return result
end

local function ScanReputations()
    local result = {}
    if not GetNumFactions or not GetFactionInfo then return result end
    for index = 1, (GetNumFactions() or 0) do
        local name, _, standingId, barMin, barMax, barValue, atWarWith,
            canToggleAtWar, isHeader, isCollapsed, hasRep, isWatched =
            GetFactionInfo(index)
        if name then
            local standingText = standingId
                and _G["FACTION_STANDING_LABEL" .. standingId] or nil
            result[#result + 1] = {
                name = name,
                standingId = standingId,
                standingText = standingText,
                barMin = barMin,
                barMax = barMax,
                barValue = barValue,
                atWarWith = IsTrue(atWarWith),
                canToggleAtWar = IsTrue(canToggleAtWar),
                isHeader = IsTrue(isHeader),
                isCollapsed = IsTrue(isCollapsed),
                isWatched = IsTrue(isWatched),
                hasRep = IsTrue(hasRep)
            }
        end
    end
    return result
end

local function ScanLocation()
    if SetMapToCurrentZone then pcall(SetMapToCurrentZone) end
    local x, y = 0, 0
    if GetPlayerMapPosition then
        x, y = GetPlayerMapPosition("player")
    end
    local instanceName, instanceType, difficulty, difficultyName =
        SafeCall("GetInstanceInfo")
    local bindZone, bindSubZone = SafeCall("GetBindLocation")
    local bindLocation = nil
    if bindZone then
        bindLocation = bindSubZone and bindSubZone ~= ""
            and (bindZone .. " · " .. bindSubZone) or bindZone
    end
    return {
        zoneText = GetZoneText and GetZoneText() or nil,
        realZoneText = GetRealZoneText and GetRealZoneText() or nil,
        subZoneText = GetSubZoneText and GetSubZoneText() or nil,
        mapName = SafeCall("GetMapName"),
        mapAreaId = SafeCall("GetCurrentMapAreaID"),
        x = x,
        y = y,
        instanceName = instanceName,
        instanceType = instanceType,
        difficulty = difficulty,
        difficultyName = difficultyName,
        isInInstance = IsTrue(SafeCall("IsInInstance")),
        bindLocation = bindLocation,
        bindZone = bindZone,
        bindSubZone = bindSubZone
    }
end

local function LoadPvpQueue()
    pvpEvents = {}
    if type(PandaWOWBridgePayload) ~= "table" then
        return
    end
    if type(PandaWOWBridgePayload.pvpEvents) == "table" then
        pvpEvents = PandaWOWBridgePayload.pvpEvents
    end
end

local function IsPlayerGuid(guid)
    if type(guid) ~= "string" or guid == "" then
        return false
    end
    if guid:find("^Player%-", 1, true) then
        return true
    end
    -- Hex GUID: high type nibble 0 = Player; pets/creatures use other prefixes.
    return guid:sub(1, 6) == "0x0000"
end

local function PvpPlayerInfo(guid, fallbackName)
    local className, classToken, raceName, raceToken, sex, name, realm
    if guid and IsPlayerGuid(guid) and GetPlayerInfoByGUID then
        local ok
        ok, className, classToken, raceName, raceToken, sex, name, realm =
            pcall(GetPlayerInfoByGUID, guid)
        if not ok then
            className, classToken, raceName, raceToken, sex, name, realm =
                nil, nil, nil, nil, nil, nil, nil
        end
    end
    local displayName = fallbackName or name
    if displayName and realm and realm ~= "" and not displayName:find("-", 1, true) then
        displayName = displayName .. "-" .. realm
    end
    return displayName, className, classToken, raceName, sex
end

local function AddPvpEvent(kind, opponentGuid, opponentName)
    local ownerName = UnitName("player")
    local ownerRealm = GetRealmName()
    if not ownerName or not ownerRealm or (not opponentName and not opponentGuid) then return end
    pvpEventSequence = pvpEventSequence + 1
    local location = ScanLocation()
    local displayName, className, classToken, raceName, sex =
        PvpPlayerInfo(opponentGuid, opponentName)
    if not displayName then return end
    pvpEvents[#pvpEvents + 1] = {
        eventId = table.concat({
            pvpSessionId,
            tostring(pvpEventSequence),
            kind,
            opponentGuid or displayName or "unknown"
        }, ":"),
        kind = kind,
        occurredAt = time(),
        ownerName = ownerName,
        ownerRealm = ownerRealm,
        ownerGuid = UnitGUID("player"),
        opponentGuid = opponentGuid,
        opponentName = displayName,
        opponentClassName = className,
        opponentClassToken = classToken,
        opponentRaceName = raceName,
        opponentSex = sex,
        zoneText = location.zoneText,
        subZoneText = location.subZoneText,
        mapName = location.mapName,
        mapAreaId = location.mapAreaId,
        x = location.x,
        y = location.y,
        instanceName = location.instanceName,
        instanceType = location.instanceType
    }
    MarkDirty(
        "pvp",
        tostring(kind) .. " recorded for "
            .. tostring(displayName or opponentGuid or "unknown"))
end

local pvpDamageEvents = {
    SWING_DAMAGE = true,
    RANGE_DAMAGE = true,
    SPELL_DAMAGE = true,
    SPELL_PERIODIC_DAMAGE = true,
    DAMAGE_SHIELD = true,
    DAMAGE_SPLIT = true
}

local function IsPlayerCombatObject(flags)
    return type(flags) == "number"
        and bit and bit.band
        and bit.band(flags, COMBATLOG_OBJECT_TYPE_PLAYER or 0x00000400) ~= 0
end

local function RecordPvpDeath(guid, name)
    if pvpDeathRecorded then return end
    if not guid and pvpLastAttacker and time() - pvpLastAttacker.at <= 60 then
        guid = pvpLastAttacker.guid
        name = pvpLastAttacker.name
    end
    if not guid and not name then return end
    AddPvpEvent("death", guid, name)
    pvpDeathRecorded = true
    pvpFirstAttacks = {}
end

local function HandlePvpCombatLog(...)
    local _, subEvent, _, sourceGuid, sourceName, sourceFlags, _,
        destGuid, destName = ...
    local playerGuid = UnitGUID("player")
    if not playerGuid then return end

    if pvpDamageEvents[subEvent]
        and destGuid == playerGuid
        and sourceGuid ~= playerGuid
        and IsPlayerCombatObject(sourceFlags)
        and IsPlayerGuid(sourceGuid) then
        local key = sourceGuid or sourceName
        local now = time()
        pvpLastAttacker = { guid = sourceGuid, name = sourceName, at = now }
        if not UnitIsDeadOrGhost or not UnitIsDeadOrGhost("player") then
            pvpDeathRecorded = false
        end
        if key and (not pvpFirstAttacks[key] or now - pvpFirstAttacks[key] >= 900) then
            pvpFirstAttacks[key] = now
            AddPvpEvent("attacked", sourceGuid, sourceName)
        end
    elseif subEvent == "PARTY_KILL" then
        if sourceGuid == playerGuid and IsPlayerCombatObject(select(10, ...))
            and IsPlayerGuid(destGuid) then
            AddPvpEvent("kill", destGuid, destName)
        elseif destGuid == playerGuid and IsPlayerCombatObject(sourceFlags)
            and IsPlayerGuid(sourceGuid) then
            RecordPvpDeath(sourceGuid, sourceName)
        end
    elseif subEvent == "UNIT_DIED" and destGuid == playerGuid then
        RecordPvpDeath(nil, nil)
    end
end

local function CharacterKey()
    return (GetRealmName() or "") .. "\031" .. (UnitName("player") or "")
end

local function RefreshSessionCache(scheduleGuildScan)
    BridgeDebug(
        "session-cache",
        "refresh started, guildScan=" .. tostring(scheduleGuildScan == true))
    lastInventory = ScanContainers(0, NUM_BAG_SLOTS or 4)
    lastFriends = ScanFriends()
    lastIgnores = ScanIgnores()
    lastQuests = ScanQuests()
    lastReputations = ScanReputations()
    if scheduleGuildScan then BeginGuildScan() end
    BridgeDebug(
        "session-cache",
        "refresh finished, inventory=" .. tostring(#lastInventory)
            .. ", friends=" .. tostring(#lastFriends)
            .. ", ignores=" .. tostring(#lastIgnores)
            .. ", quests=" .. tostring(#lastQuests)
            .. ", reputations=" .. tostring(#lastReputations))
end

local function CalendarEventIdentity(title, calendarType, eventType, texture)
    return table.concat({
        title or "",
        calendarType or "",
        eventType or "",
        texture or ""
    }, "\031")
end

local function IsPublicCalendarEvent(calendarType)
    return calendarType == "HOLIDAY" or calendarType == "SYSTEM"
end

local function CalendarEventDescription(monthOffset, day, eventIndex)
    if not CalendarOpenEvent or not CalendarGetEventInfo then return nil end
    local opened = pcall(CalendarOpenEvent, monthOffset, day, eventIndex)
    if not opened then return nil end
    local ok, _, description = pcall(CalendarGetEventInfo)
    if CalendarCloseEvent then pcall(CalendarCloseEvent) end
    if ok and type(description) == "string" and description ~= "" then
        return description
    end
    return nil
end

local function ScanCalendarEvents()
    if not CalendarGetNumDayEvents or not CalendarGetDayEvent then return {} end

    local now = time()
    local current = date("*t", now)
    local currentYear = current.year
    local currentMonth = current.month
    local occurrences = {}

    -- Include the previous month so a long-running event remains active, and
    -- keep two months ahead for the next-event card.
    for dayOffset = -31, 60 do
        local target = date("*t", now + dayOffset * 86400)
        local monthOffset =
            (target.year - currentYear) * 12 + (target.month - currentMonth)
        local okCount, count = pcall(
            CalendarGetNumDayEvents,
            monthOffset,
            target.day)
        if okCount and type(count) == "number" then
            for eventIndex = 1, count do
                local ok, title, hour, minute, calendarType, sequenceType,
                    eventType, texture = pcall(
                        CalendarGetDayEvent,
                        monthOffset,
                        target.day,
                        eventIndex)
                if ok
                    and type(title) == "string"
                    and title ~= ""
                    and IsPublicCalendarEvent(calendarType) then
                    local eventHour = tonumber(hour) or 0
                    local eventMinute = tonumber(minute) or 0
                    local dayAt = time({
                        year = target.year,
                        month = target.month,
                        day = target.day,
                        hour = 0,
                        min = 0,
                        sec = 0
                    })
                    occurrences[#occurrences + 1] = {
                        identity = CalendarEventIdentity(
                            title, calendarType, eventType, texture),
                        title = title,
                        hour = eventHour,
                        minute = eventMinute,
                        calendarType = calendarType,
                        sequenceType = sequenceType,
                        eventType = eventType,
                        texture = texture,
                        dayAt = dayAt,
                        eventAt = time({
                            year = target.year,
                            month = target.month,
                            day = target.day,
                            hour = eventHour,
                            min = eventMinute,
                            sec = 0
                        }),
                        monthOffset = monthOffset,
                        day = target.day,
                        eventIndex = eventIndex
                    }
                end
            end
        end
    end

    table.sort(occurrences, function(left, right)
        if left.identity == right.identity then
            return left.dayAt < right.dayAt
        end
        return left.identity < right.identity
    end)

    local groups = {}
    for _, occurrence in ipairs(occurrences) do
        local group = groups[#groups]
        if not group
            or group.identity ~= occurrence.identity
            or occurrence.dayAt - group.lastDayAt > 129600 then
            group = {
                identity = occurrence.identity,
                title = occurrence.title,
                calendarType = occurrence.calendarType,
                eventType = occurrence.eventType,
                texture = occurrence.texture,
                first = occurrence,
                last = occurrence,
                lastDayAt = occurrence.dayAt
            }
            groups[#groups + 1] = group
        else
            group.last = occurrence
            group.lastDayAt = occurrence.dayAt
        end
    end

    local result = {}
    for _, group in ipairs(groups) do
        local startAt = group.first.eventAt
        local endAt
        if group.last.dayAt == group.first.dayAt then
            endAt = group.last.dayAt + 86399
        else
            endAt = group.last.eventAt
            if endAt <= startAt or group.last.hour == 0 and group.last.minute == 0 then
                endAt = group.last.dayAt + 86399
            end
        end
        result[#result + 1] = {
            title = group.title,
            description = CalendarEventDescription(
                group.first.monthOffset,
                group.first.day,
                group.first.eventIndex),
            calendarType = group.calendarType,
            eventType = group.eventType,
            texture = group.texture,
            startAt = startAt,
            endAt = endAt,
            capturedAt = now
        }
    end
    return result
end

local function ScanCharacter()
    local name, realm = UnitName("player"), GetRealmName()
    local guildName, guildRankName, guildRankIndex = GetGuildInfo("player")
    local specialization = GetSpecialization and GetSpecialization() or nil
    local specializationId, specializationName
    if specialization and GetSpecializationInfo then
        specializationId, specializationName = GetSpecializationInfo(specialization)
    end

    return {
        capturedAt = time(),
        name = name,
        realm = realm,
        guid = UnitGUID("player"),
        className = UnitClass("player"),
        classToken = select(2, UnitClass("player")),
        raceName = UnitRace("player"),
        raceToken = select(2, UnitRace("player")),
        sex = UnitSex("player"),
        level = UnitLevel("player"),
        faction = UnitFactionGroup("player"),
        guildName = guildName,
        guildRankName = guildRankName,
        guildRankIndex = guildRankIndex,
        money = GetMoney(),
        totalTimePlayed = lastTotalTimePlayed,
        levelTimePlayed = lastLevelTimePlayed,
        specializationId = specializationId,
        specializationIndex = specialization,
        specializationName = specializationName,
        equipment = ScanEquipment(),
        inventory = lastInventory,
        talents = ScanTalents(),
        glyphs = ScanGlyphs(),
        friends = lastFriends,
        ignores = lastIgnores,
        quests = lastQuests,
        professions = ScanProfessions(),
        guild = lastGuild,
        guildBank = lastGuildBank,
        guildBankCapturedAt = lastGuildBankCapturedAt,
        bank = lastBank,
        bankCapturedAt = lastBankCapturedAt,
        stats = ScanStats(),
        currencies = ScanCurrencies(),
        reputations = lastReputations,
        location = ScanLocation()
    }
end

local function SameCharacter(left, right)
    if type(left) ~= "table" or type(right) ~= "table" then return false end
    if left.guid and left.guid ~= "" and right.guid and right.guid ~= "" then
        return left.guid == right.guid
    end
    return string.lower(left.realm or "") == string.lower(right.realm or "")
        and string.lower(left.name or "") == string.lower(right.name or "")
end

local function SaveSnapshot()
    if not sessionInitialized or not UnitExists("player") then
        snapshotSaveDelay = 1.0
        BridgeDebug("save-snapshot", "skipped, session is not ready")
        return
    end
    BridgeDebug("save-snapshot", "started")
    local previous
    if type(PandaWOWBridgePayload) == "table" then
        previous = PandaWOWBridgePayload
    end
    local root = {
        schemaVersion = SCHEMA_VERSION,
        generatedAt = time(),
        calendarCapturedAt = lastCalendarCapturedAt,
        calendarEvents = lastCalendarEvents or {},
        chatEvents = chatEvents,
        encounteredCharacters = EncounteredCharactersList(),
        pvpEvents = pvpEvents,
        characters = {}
    }
    local character = ScanCharacter()

    -- SavedVariables are account-wide. Preserve snapshots written by other
    -- characters and replace only the current character's record.
    for _, stored in ipairs(
        type(previous) == "table"
            and type(previous.characters) == "table"
            and previous.characters
            or {}) do
        if not SameCharacter(stored, character) then
            root.characters[#root.characters + 1] = stored
        end
    end
    root.characters[#root.characters + 1] = character
    PandaWOWBridgePayload = root
    dirty = false
    snapshotSaveDelay = nil
    BridgeDebug(
        "save-snapshot",
        "finished, characters=" .. tostring(#root.characters)
            .. ", pvpEvents=" .. tostring(#pvpEvents)
            .. ", chatEvents=" .. tostring(#chatEvents)
            .. ", calendarEvents=" .. tostring(#(lastCalendarEvents or {})))
end

local events = {
    "PLAYER_LOGIN", "PLAYER_ENTERING_WORLD", "PLAYER_EQUIPMENT_CHANGED",
    "PLAYER_MONEY", "PLAYER_TALENT_UPDATE",
    "GLYPH_ADDED", "GLYPH_UPDATED", "GLYPH_REMOVED",
    "SKILL_LINES_CHANGED", "TRADE_SKILL_UPDATE",
    "FRIENDLIST_UPDATE", "IGNORELIST_UPDATE",
    "GUILD_ROSTER_UPDATE", "GUILD_EVENT_LOG_UPDATE",
    "TIME_PLAYED_MSG",
    "GUILDBANKFRAME_OPENED", "GUILDBANKFRAME_CLOSED",
    "GUILDBANKBAGSLOTS_CHANGED", "GUILDBANK_UPDATE_TABS",
    "GUILDBANKLOG_UPDATE", "GUILDBANK_UPDATE_MONEY",
    "BANKFRAME_OPENED", "BANKFRAME_CLOSED",
    "COMBAT_LOG_EVENT_UNFILTERED", "PLAYER_DEAD",
    "PLAYER_ALIVE", "PLAYER_UNGHOST",
    "GROUP_ROSTER_UPDATE",
    "CHAT_MSG_CHANNEL", "CHAT_MSG_WHISPER", "CHAT_MSG_WHISPER_INFORM",
    "CHAT_MSG_GUILD", "CHAT_MSG_OFFICER", "CHAT_MSG_SAY", "CHAT_MSG_YELL",
    "CHAT_MSG_PARTY", "CHAT_MSG_PARTY_LEADER",
    "CHAT_MSG_RAID", "CHAT_MSG_RAID_LEADER", "CHAT_MSG_RAID_WARNING",
    "CHAT_MSG_INSTANCE_CHAT", "CHAT_MSG_INSTANCE_CHAT_LEADER",
    "PLAYER_LOGOUT"
}
for _, event in ipairs(events) do
    -- Private 5.4.8 clients may omit individual retail events.
    pcall(frame.RegisterEvent, frame, event)
end

frame:SetScript("OnEvent", function(_, event, ...)
    local arg1 = ...
    if event == "BANKFRAME_OPENED" then
        BridgeDebug("event:" .. event, "personal bank update scheduled")
        bankOpen = true
        personalBankScanTask = nil
        personalBankScanDelay = 0.25
        MarkDirty("event:" .. event, "bank open state changed")
    elseif event == "BANKFRAME_CLOSED" then
        BridgeDebug("event:" .. event, "personal bank closing, snapshot deferred")
        if personalBankScanDelay and not personalBankScanTask then
            BeginPersonalBankScan()
        end
        bankOpen = false
        personalBankScanDelay = nil
        MarkDirty("event:" .. event, "bank cache updated, save deferred to logout")
    elseif event == "GUILDBANKFRAME_OPENED" then
        BridgeDebug("event:" .. event, "guild bank update started")
        guildBankOpen = true
        guildBankQueryTab = 1
        guildBankQueryLogTab = nil
        guildBankScanTask = nil
    elseif event == "GUILDBANKBAGSLOTS_CHANGED"
        or event == "GUILDBANK_UPDATE_TABS"
        or event == "GUILDBANKLOG_UPDATE"
        or event == "GUILDBANK_UPDATE_MONEY" then
        BridgeDebug("event:" .. event, "guild bank update event received")
    elseif event == "GUILDBANKFRAME_CLOSED" then
        BridgeDebug("event:" .. event, "guild bank closing, snapshot deferred")
        if guildBankQueryTab or guildBankQueryLogTab then
            BridgeDebug("guild-bank", "server query incomplete, next open will rescan")
        end
        guildBankOpen = false
        guildBankQueryTab = nil
        guildBankQueryLogTab = nil
        MarkDirty("event:" .. event, "guild bank cache updated, save deferred to logout")
    elseif event == "PLAYER_LOGIN" then
        BridgeDebug("event:" .. event, "initial character update started")
        -- Heavy scans only on login/logout. Request roster/log/friends once here;
        -- do not call GuildRoster inside ScanGuild (causes roster update loop).
        guildRosterResponsePending = GuildRoster ~= nil
        guildEventResponsePending = QueryGuildEventLog ~= nil
        friendsResponsePending = ShowFriends ~= nil
        if GuildRoster then pcall(GuildRoster) end
        if QueryGuildEventLog then pcall(QueryGuildEventLog) end
        if ShowFriends then pcall(ShowFriends) end
        if RequestTimePlayed then pcall(RequestTimePlayed) end
        LoadPvpQueue()
        LoadChatQueue()
        LoadEncounteredCharacters()
        ResetChatSessions()
        ScanGroupEncounters()
        RefreshSessionCache(true)
        lastCalendarEvents = ScanCalendarEvents()
        lastCalendarCapturedAt = time()
        calendarRescanDelay = 2.0
        sessionInitialized = true
        MarkDirty("event:" .. event, "initial snapshot queued")
    elseif event == "FRIENDLIST_UPDATE" then
        if friendsResponsePending then
            friendsResponsePending = false
            lastFriends = ScanFriends()
            MarkDirty("friends", "friend list refreshed, count=" .. tostring(#lastFriends))
        end
    elseif event == "IGNORELIST_UPDATE" then
        lastIgnores = ScanIgnores()
        MarkDirty("ignores", "ignore list refreshed, count=" .. tostring(#lastIgnores))
    elseif event == "GUILD_ROSTER_UPDATE" then
        if guildRosterResponsePending then
            guildRosterResponsePending = false
            guildRefreshDelay = 0.75
            BridgeDebug("guild-roster", "roster response received, scan delayed")
        end
    elseif event == "GUILD_EVENT_LOG_UPDATE" then
        if guildEventResponsePending then
            guildEventResponsePending = false
            guildRefreshDelay = 0.75
            BridgeDebug("guild-events", "event log response received, scan delayed")
        end
    elseif event == "TIME_PLAYED_MSG" then
        local totalTime, levelTime = ...
        lastTotalTimePlayed = tonumber(totalTime)
        lastLevelTimePlayed = tonumber(levelTime)
        MarkDirty(
            "time-played",
            "total=" .. tostring(lastTotalTimePlayed)
                .. ", level=" .. tostring(lastLevelTimePlayed))
    elseif event == "SKILL_LINES_CHANGED" or event == "TRADE_SKILL_UPDATE" then
        MarkDirty("professions", "update event=" .. tostring(event))
    elseif event == "COMBAT_LOG_EVENT_UNFILTERED" then
        HandlePvpCombatLog(...)
    elseif event == "GROUP_ROSTER_UPDATE" or event == "PLAYER_ENTERING_WORLD" then
        ResetChatSessions()
        ScanGroupEncounters()
        MarkDirty("chat-session", "group or world context changed")
    elseif event:match("^CHAT_MSG_") then
        HandleChatEvent(event, ...)
    elseif event == "PLAYER_DEAD" then
        BridgeDebug("event:" .. event, "death handler triggered")
        RecordPvpDeath(nil, nil)
        pvpFirstAttacks = {}
    elseif event == "PLAYER_ALIVE" or event == "PLAYER_UNGHOST" then
        BridgeDebug("event:" .. event, "pvp death state reset")
        pvpDeathRecorded = false
        pvpLastAttacker = nil
    elseif event == "PLAYER_LOGOUT" then
        BridgeDebug("event:" .. event, "final refresh and save started")
        -- Do not begin asynchronous work while the client is shutting down.
        -- Cached bank/guild data was already updated by their chunked scans.
        RefreshSessionCache(false)
        SaveSnapshot()
    elseif event ~= "ADDON_LOADED" or arg1 == ADDON_NAME then
        MarkDirty("event:" .. tostring(event), "generic snapshot update queued")
    end
end)

frame:SetScript("OnUpdate", function(_, delta)
    local now = GetTime and GetTime() or 0
    if guildRefreshDelay then
        guildRefreshDelay = guildRefreshDelay - delta
        if guildRefreshDelay <= 0 then
            guildRefreshDelay = nil
            BridgeDebug("guild-refresh-delay", "delay elapsed, guild scan begins")
            BeginGuildScan()
        end
    end
    if guildScanTask and now >= (guildScanTask.nextAt or 0) then
        ProcessGuildScan()
    end
    if bankOpen and personalBankScanDelay then
        personalBankScanDelay = personalBankScanDelay - delta
        if personalBankScanDelay <= 0 then
            personalBankScanDelay = nil
            BeginPersonalBankScan()
        end
    end
    if personalBankScanTask
        and now >= (personalBankScanTask.nextAt or 0) then
        ProcessPersonalBankScan()
    end
    if calendarRescanDelay then
        calendarRescanDelay = calendarRescanDelay - delta
        if calendarRescanDelay <= 0 then
            BridgeDebug("calendar", "delayed rescan started")
            lastCalendarEvents = ScanCalendarEvents()
            lastCalendarCapturedAt = time()
            calendarRescanDelay = nil
            MarkDirty(
                "calendar",
                "delayed rescan finished, events="
                    .. tostring(#(lastCalendarEvents or {})))
        end
    end
    if guildBankOpen and guildBankQueryTab then
        local tabCount = GetNumGuildBankTabs and GetNumGuildBankTabs() or 0
        while guildBankQueryTab <= tabCount do
            local _, _, isViewable = GetGuildBankTabInfo(guildBankQueryTab)
            local current = guildBankQueryTab
            guildBankQueryTab = guildBankQueryTab + 1
            if isViewable == true or isViewable == 1 then
                BridgeDebug("guild-bank-query", "request tab " .. tostring(current))
                if QueryGuildBankTab then pcall(QueryGuildBankTab, current) end
            end
        end
        guildBankQueryTab = nil
        BeginGuildBankLogQueries()
    elseif guildBankOpen and guildBankQueryLogTab then
        local tabCount = GetNumGuildBankTabs and GetNumGuildBankTabs() or 0
        while guildBankQueryLogTab <= tabCount + 1 do
            local logTab = guildBankQueryLogTab
            BridgeDebug("guild-bank-log", "request tab " .. tostring(logTab))
            if QueryGuildBankLog then pcall(QueryGuildBankLog, logTab) end
            guildBankQueryLogTab = logTab + 1
        end
        guildBankQueryLogTab = nil
        CaptureGuildBankSnapshot()
    end
    if guildBankScanTask
        and now >= (guildBankScanTask.nextAt or 0) then
        ProcessGuildBankScan()
    end
    if dirty and snapshotSaveDelay then
        snapshotSaveDelay = snapshotSaveDelay - delta
        if snapshotSaveDelay <= 0 then
            SaveSnapshot()
        end
    end
end)
