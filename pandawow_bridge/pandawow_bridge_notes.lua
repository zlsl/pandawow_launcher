local NOTES_SCHEMA_VERSION = 1
local SAVE_DELAY = 1.0

local notesFrame = CreateFrame("Frame")
local notesDirty = false
local notesElapsed = 0
local memoryPayload = nil

local function NotesTimestamp()
    local clock = date and date("%H:%M:%S") or "?"
    local uptime = GetTime and string.format("%.3f", GetTime()) or "?"
    return clock .. " +" .. uptime
end

local function NotesDebug(block, message)
    if PandaWOWBridgeDebug ~= true then
        return
    end
    local line = "|cff66ccff[PandaWOW Bridge debug]|r "
        .. NotesTimestamp() .. " |cffffff00notes:" .. tostring(block) .. "|r"
    if message and message ~= "" then
        line = line .. " - " .. tostring(message)
    end
    if DEFAULT_CHAT_FRAME and DEFAULT_CHAT_FRAME.AddMessage then
        DEFAULT_CHAT_FRAME:AddMessage(line)
    elseif print then
        print(line)
    end
end

local function JsonEscape(value)
    return value:gsub('[%z\1-\31\\"]', function(char)
        local escapes = {
            ['"'] = '\\"', ['\\'] = '\\\\', ['\b'] = '\\b',
            ['\f'] = '\\f', ['\n'] = '\\n', ['\r'] = '\\r', ['\t'] = '\\t'
        }
        return escapes[char] or char
    end)
end

local function Utf8FromCodePoint(code)
    if not code or code < 0 then return "" end
    if code < 0x80 then
        return string.char(code)
    end
    if code < 0x800 then
        return string.char(
            0xC0 + math.floor(code / 0x40),
            0x80 + (code % 0x40))
    end
    if code < 0x10000 then
        return string.char(
            0xE0 + math.floor(code / 0x1000),
            0x80 + math.floor(code / 0x40) % 0x40,
            0x80 + (code % 0x40))
    end
    return "?"
end

local function NormalizeKeyPart(value)
    return string.lower(value or "")
end

local function CharacterKeysEqual(left, right)
    local leftRealm, leftName = string.match(left or "", "^(.-)|(.+)$")
    local rightRealm, rightName = string.match(right or "", "^(.-)|(.+)$")
    if not leftRealm or not rightRealm then
        return NormalizeKeyPart(left) == NormalizeKeyPart(right)
    end
    return NormalizeKeyPart(leftRealm) == NormalizeKeyPart(rightRealm)
        and NormalizeKeyPart(leftName) == NormalizeKeyPart(rightName)
end

local function FindCharacterKey(characterNotes, key)
    if characterNotes[key] then return key end
    for storedKey in pairs(characterNotes) do
        if CharacterKeysEqual(storedKey, key) then
            return storedKey
        end
    end
    return nil
end

local function IsArray(value)
    local count = 0
    local maximum = 0
    for key in pairs(value) do
        if type(key) ~= "number" or key < 1 or key % 1 ~= 0 then
            return false, 0
        end
        count = count + 1
        if key > maximum then maximum = key end
    end
    return maximum == count, maximum
end

local function EncodeJson(value, seen)
    local valueType = type(value)
    if valueType == "nil" then return "null" end
    if valueType == "boolean" then return value and "true" or "false" end
    if valueType == "number" then
        if value ~= value or value == math.huge or value == -math.huge then
            return "null"
        end
        return tostring(value)
    end
    if valueType == "string" then return '"' .. JsonEscape(value) .. '"' end
    if valueType ~= "table" then return "null" end

    seen = seen or {}
    if seen[value] then return "null" end
    seen[value] = true

    local array, length = IsArray(value)
    local parts = {}
    if array then
        for index = 1, length do
            parts[#parts + 1] = EncodeJson(value[index], seen)
        end
        seen[value] = nil
        return "[" .. table.concat(parts, ",") .. "]"
    end

    local keys = {}
    for key in pairs(value) do
        if type(key) == "string" then keys[#keys + 1] = key end
    end
    table.sort(keys)
    for _, key in ipairs(keys) do
        parts[#parts + 1] = EncodeJson(key, seen) .. ":" .. EncodeJson(value[key], seen)
    end
    seen[value] = nil
    return "{" .. table.concat(parts, ",") .. "}"
end

local function SkipWhitespace(text, index)
    while index <= #text do
        local char = text:sub(index, index)
        if char ~= " " and char ~= "\t" and char ~= "\n" and char ~= "\r" then
            break
        end
        index = index + 1
    end
    return index
end

local function DecodeString(text, index)
    local quote = text:sub(index, index)
    index = index + 1
    local parts = {}
    while index <= #text do
        local char = text:sub(index, index)
        if char == quote then
            return table.concat(parts), index + 1
        end
        if char == "\\" then
            index = index + 1
            if index > #text then break end
            local escaped = text:sub(index, index)
            if escaped == "u" then
                local hex = text:sub(index + 1, index + 4)
                if #hex == 4 and string.match(hex, "^[0-9a-fA-F][0-9a-fA-F][0-9a-fA-F][0-9a-fA-F]$") then
                    index = index + 4
                    parts[#parts + 1] = Utf8FromCodePoint(tonumber(hex, 16))
                else
                    parts[#parts + 1] = "u"
                end
            else
                local map = { n = "\n", r = "\r", t = "\t", b = "\b", f = "\f", ['"'] = '"', ['\\'] = "\\" }
                parts[#parts + 1] = map[escaped] or escaped
            end
        else
            parts[#parts + 1] = char
        end
        index = index + 1
    end
    return nil, index
end

local function DecodeNumber(text, index)
    local start = index
    while index <= #text do
        local char = text:sub(index, index)
        if not char:match("[%d%+%-%.eE]") then break end
        index = index + 1
    end
    local value = tonumber(text:sub(start, index - 1))
    return value, index
end

local function DecodeValue(text, index)
    index = SkipWhitespace(text, index)
    if index > #text then return nil, index end
    local char = text:sub(index, index)
    if char == '"' then return DecodeString(text, index) end
    if char == "{" then
        local object = {}
        index = index + 1
        index = SkipWhitespace(text, index)
        if text:sub(index, index) == "}" then return object, index + 1 end
        while index <= #text do
            local key
            key, index = DecodeString(text, index)
            index = SkipWhitespace(text, index)
            if text:sub(index, index) ~= ":" then return nil, index end
            index = index + 1
            local value
            value, index = DecodeValue(text, index)
            object[key] = value
            index = SkipWhitespace(text, index)
            local separator = text:sub(index, index)
            if separator == "}" then return object, index + 1 end
            if separator ~= "," then return nil, index end
            index = index + 1
        end
        return object, index
    end
    if char == "[" then
        local array = {}
        index = index + 1
        index = SkipWhitespace(text, index)
        if text:sub(index, index) == "]" then return array, index + 1 end
        while index <= #text do
            local value
            value, index = DecodeValue(text, index)
            array[#array + 1] = value
            index = SkipWhitespace(text, index)
            local separator = text:sub(index, index)
            if separator == "]" then return array, index + 1 end
            if separator ~= "," then return nil, index end
            index = index + 1
        end
        return array, index
    end
    if text:sub(index, index + 3) == "true" then return true, index + 4 end
    if text:sub(index, index + 4) == "false" then return false, index + 5 end
    if text:sub(index, index + 3) == "null" then return nil, index + 4 end
    return DecodeNumber(text, index)
end

local function DecodeJson(text)
    if type(text) ~= "string" or text == "" then return nil end
    local value = DecodeValue(text, 1)
    return value
end

local function CreateEmptyPayload()
    return {
        schemaVersion = NOTES_SCHEMA_VERSION,
        updatedAt = 0,
        characterNotes = {},
        generalNotes = { updatedAt = 0, notes = {} }
    }
end

local function CloneNote(note)
    return {
        id = note.id,
        title = note.title or "",
        body = note.body or "",
        updatedAt = note.updatedAt or 0,
        deleted = note.deleted and true or false
    }
end

local function MergeNotes(left, right)
    local merged = {}
    for _, note in ipairs(left or {}) do
        if note.id then merged[note.id] = CloneNote(note) end
    end
    for _, note in ipairs(right or {}) do
        if not note.id then
        elseif not merged[note.id] or (note.updatedAt or 0) >= (merged[note.id].updatedAt or 0) then
            merged[note.id] = CloneNote(note)
        end
    end
    local list = {}
    for _, note in pairs(merged) do list[#list + 1] = note end
    table.sort(list, function(a, b)
        if a.updatedAt == b.updatedAt then
            return (a.title or "") < (b.title or "")
        end
        return (a.updatedAt or 0) > (b.updatedAt or 0)
    end)
    local updatedAt = 0
    for _, note in ipairs(list) do
        if (note.updatedAt or 0) > updatedAt then updatedAt = note.updatedAt end
    end
    return list, updatedAt
end

local function FindCharacterCollection(characterNotes, key)
    if not characterNotes then return nil end
    if characterNotes[key] then return characterNotes[key] end
    for storedKey, collection in pairs(characterNotes) do
        if CharacterKeysEqual(storedKey, key) then
            return collection
        end
    end
    return nil
end

local function CollectCharacterKeys(left, right)
    local list = {}
    local function add(key)
        for index = 1, #list do
            if CharacterKeysEqual(list[index], key) then return end
        end
        list[#list + 1] = key
    end
    for key in pairs(left.characterNotes or {}) do add(key) end
    for key in pairs(right.characterNotes or {}) do add(key) end
    return list
end

local function MergePayload(left, right)
    left = left or CreateEmptyPayload()
    right = right or CreateEmptyPayload()
    local result = CreateEmptyPayload()

    for _, key in ipairs(CollectCharacterKeys(left, right)) do
        local leftCollection = FindCharacterCollection(left.characterNotes, key)
        local rightCollection = FindCharacterCollection(right.characterNotes, key)
        local notes, updatedAt = MergeNotes(
            leftCollection and leftCollection.notes,
            rightCollection and rightCollection.notes)
        result.characterNotes[key] = { updatedAt = updatedAt, notes = notes }
    end

    local generalNotes, generalUpdatedAt = MergeNotes(
        left.generalNotes and left.generalNotes.notes,
        right.generalNotes and right.generalNotes.notes)
    result.generalNotes = { updatedAt = generalUpdatedAt, notes = generalNotes }
    result.updatedAt = math.max(
        left.updatedAt or 0,
        right.updatedAt or 0,
        generalUpdatedAt or 0)
    for _, collection in pairs(result.characterNotes) do
        if collection.updatedAt > result.updatedAt then
            result.updatedAt = collection.updatedAt
        end
    end
    return result
end

local function ReadStoredPayload()
    if type(PandaWOWBridgeNotes) == "string" and PandaWOWBridgeNotes ~= "" then
        local decoded = DecodeJson(PandaWOWBridgeNotes)
        if type(decoded) == "table" then return decoded end
    end
    return CreateEmptyPayload()
end

local function GetCharacterKey()
    local realm = GetRealmName and GetRealmName() or ""
    local name = UnitName and UnitName("player") or ""
    return realm .. "|" .. name
end

local function EnsureMemory()
    if not memoryPayload then
        memoryPayload = MergePayload(ReadStoredPayload(), CreateEmptyPayload())
    end
    return memoryPayload
end

local function GetCollection(scope)
    local payload = EnsureMemory()
    if scope == "general" then
        return payload.generalNotes
    end
    local key = GetCharacterKey()
    local storedKey = FindCharacterKey(payload.characterNotes, key) or key
    if not payload.characterNotes[storedKey] then
        payload.characterNotes[storedKey] = { updatedAt = 0, notes = {} }
    end
    return payload.characterNotes[storedKey]
end

local function MarkDirty(block, message)
    notesDirty = true
    notesElapsed = 0
    NotesDebug(block or "dirty", message or "notes update queued")
end

local function SaveNotesNow(reason)
    NotesDebug("save", "started" .. (reason and (", reason=" .. reason) or ""))
    local filePayload = ReadStoredPayload()
    memoryPayload = MergePayload(filePayload, EnsureMemory())
    memoryPayload.schemaVersion = NOTES_SCHEMA_VERSION
    memoryPayload.updatedAt = time()
    PandaWOWBridgeNotes = EncodeJson(memoryPayload)
    notesDirty = false
    NotesDebug(
        "save",
        "finished, characterScopes="
            .. tostring(memoryPayload.characterNotes and #CollectCharacterKeys(memoryPayload, CreateEmptyPayload()) or 0)
            .. ", generalNotes="
            .. tostring(memoryPayload.generalNotes and #(memoryPayload.generalNotes.notes or {}) or 0))
end

local function FilterVisible(notes)
    local result = {}
    for _, note in ipairs(notes or {}) do
        if not note.deleted then result[#result + 1] = CloneNote(note) end
    end
    return result
end

PandaWOWBridgeNotesApi = {
    Load = function()
        memoryPayload = MergePayload(ReadStoredPayload(), CreateEmptyPayload())
        NotesDebug("load", "payload loaded")
        return memoryPayload
    end,
    SaveNow = SaveNotesNow,
    GetCharacterNotes = function()
        local collection = GetCollection("character")
        return FilterVisible(collection.notes)
    end,
    GetGeneralNotes = function()
        local collection = GetCollection("general")
        return FilterVisible(collection.notes)
    end,
    CreateNote = function(scope, title)
        local collection = GetCollection(scope)
        local note = {
            id = string.format("%x%x", time(), math.random(0, 0xFFFFFF)),
            title = title or "Новая заметка",
            body = "",
            updatedAt = time(),
            deleted = false
        }
        table.insert(collection.notes, 1, note)
        collection.updatedAt = note.updatedAt
        MarkDirty("create", "scope=" .. tostring(scope) .. ", id=" .. tostring(note.id))
        return CloneNote(note)
    end,
    UpdateNote = function(scope, noteId, title, body)
        local collection = GetCollection(scope)
        for _, note in ipairs(collection.notes) do
            if note.id == noteId then
                note.title = title or ""
                note.body = body or ""
                note.updatedAt = time()
                note.deleted = false
                collection.updatedAt = note.updatedAt
                MarkDirty("update", "scope=" .. tostring(scope) .. ", id=" .. tostring(noteId))
                return CloneNote(note)
            end
        end
        return nil
    end,
    DeleteNote = function(scope, noteId)
        local collection = GetCollection(scope)
        for _, note in ipairs(collection.notes) do
            if note.id == noteId then
                note.deleted = true
                note.updatedAt = time()
                collection.updatedAt = note.updatedAt
                MarkDirty("delete", "scope=" .. tostring(scope) .. ", id=" .. tostring(noteId))
                return true
            end
        end
        return false
    end
}

notesFrame:SetScript("OnUpdate", function(_, elapsed)
    if not notesDirty then return end
    notesElapsed = notesElapsed + elapsed
    if notesElapsed >= SAVE_DELAY then
        SaveNotesNow("auto-delay")
    end
end)

notesFrame:RegisterEvent("PLAYER_LOGIN")
notesFrame:RegisterEvent("PLAYER_LOGOUT")
notesFrame:SetScript("OnEvent", function(_, event)
    if event == "PLAYER_LOGIN" then
        NotesDebug("event:" .. event, "loading notes")
        PandaWOWBridgeNotesApi.Load()
    elseif event == "PLAYER_LOGOUT" then
        NotesDebug("event:" .. event, "logout handler")
        if notesDirty then SaveNotesNow("logout") end
    end
end)
