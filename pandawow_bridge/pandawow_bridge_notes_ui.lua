local api = PandaWOWBridgeNotesApi
local activeScope = "character"
local selectedNoteId = nil

local function CreateFontString(parent, size, color)
    local fs = parent:CreateFontString(nil, "ARTWORK", size or "GameFontNormal")
    if color then fs:SetTextColor(color[1], color[2], color[3], color[4] or 1) end
    return fs
end

local function CreateButton(parent, text, width, height)
    local button = CreateFrame("Button", nil, parent, "UIPanelButtonTemplate")
    button:SetSize(width or 90, height or 22)
    button:SetText(text)
    return button
end

local mainFrame = CreateFrame("Frame", "PandaWOWBridgeNotesFrame", UIParent)
mainFrame:SetSize(560, 420)
mainFrame:SetPoint("CENTER")
mainFrame:SetMovable(true)
mainFrame:EnableMouse(true)
mainFrame:RegisterForDrag("LeftButton")
mainFrame:SetScript("OnDragStart", mainFrame.StartMoving)
mainFrame:SetScript("OnDragStop", mainFrame.StopMovingOrSizing)
mainFrame:SetBackdrop({
    bgFile = "Interface\\DialogFrame\\UI-DialogBox-Background-Dark",
    edgeFile = "Interface\\DialogFrame\\UI-DialogBox-Border",
    tile = true, tileSize = 32, edgeSize = 32,
    insets = { left = 11, right = 12, top = 12, bottom = 11 }
})
mainFrame:Hide()
tinsert(UISpecialFrames, mainFrame:GetName())

local title = CreateFontString(mainFrame, "GameFontNormalLarge")
title:SetPoint("TOP", 0, -16)
title:SetText("PandaWOW Заметки")

local closeButton = CreateFrame("Button", nil, mainFrame, "UIPanelCloseButton")
closeButton:SetPoint("TOPRIGHT", -6, -6)

local tabCharacter = CreateButton(mainFrame, "Личные", 110, 24)
tabCharacter:SetPoint("TOPLEFT", 18, -42)
local tabGeneral = CreateButton(mainFrame, "Общие", 110, 24)
tabGeneral:SetPoint("LEFT", tabCharacter, "RIGHT", 8, 0)

local listScroll = CreateFrame("ScrollFrame", "PandaWOWBridgeNotesListScroll", mainFrame, "UIPanelScrollFrameTemplate")
listScroll:SetPoint("TOPLEFT", 18, -78)
listScroll:SetSize(180, 280)
local listContent = CreateFrame("Frame", "PandaWOWBridgeNotesListContent", listScroll)
listContent:SetSize(160, 1)
listScroll:SetScrollChild(listContent)

local titleLabel = CreateFontString(mainFrame, "GameFontHighlightSmall")
titleLabel:SetPoint("TOPLEFT", 220, -78)
titleLabel:SetText("Заголовок")
local titleEdit = CreateFrame("EditBox", nil, mainFrame, "InputBoxTemplate")
titleEdit:SetAutoFocus(false)
titleEdit:SetSize(300, 24)
titleEdit:SetPoint("TOPLEFT", 220, -94)
titleEdit:SetMaxLetters(120)

local bodyLabel = CreateFontString(mainFrame, "GameFontHighlightSmall")
bodyLabel:SetPoint("TOPLEFT", 220, -126)
bodyLabel:SetText("Текст")
local bodyEdit = CreateFrame("EditBox", "PandaWOWBridgeNotesBodyEdit", mainFrame)
bodyEdit:SetMultiLine(true)
bodyEdit:SetAutoFocus(false)
bodyEdit:SetFontObject("GameFontHighlight")
bodyEdit:SetSize(300, 180)
bodyEdit:SetPoint("TOPLEFT", 220, -142)
bodyEdit:SetMaxLetters(8000)

local newButton = CreateButton(mainFrame, "Новая", 90, 24)
newButton:SetPoint("BOTTOMLEFT", 18, 18)
local deleteButton = CreateButton(mainFrame, "Удалить", 90, 24)
deleteButton:SetPoint("LEFT", newButton, "RIGHT", 8, 0)
local saveButton = CreateButton(mainFrame, "Сохранить", 100, 24)
saveButton:SetPoint("BOTTOMRIGHT", -18, 18)

local listButtons = {}

local function ClearList()
    for _, button in ipairs(listButtons) do button:Hide() end
    wipe(listButtons)
end

local function GetNotesForScope()
    if activeScope == "general" then
        return api.GetGeneralNotes()
    end
    return api.GetCharacterNotes()
end

local function PersistEditor()
    if not selectedNoteId then return end
    api.UpdateNote(activeScope, selectedNoteId, titleEdit:GetText(), bodyEdit:GetText())
end

local function SelectNote(note)
    selectedNoteId = note and note.id or nil
    titleEdit:SetText(note and note.title or "")
    bodyEdit:SetText(note and note.body or "")
end

local function RefreshList()
    ClearList()
    local notes = GetNotesForScope()
    local y = 0
    for index, note in ipairs(notes) do
        local button = listButtons[index]
        if not button then
            button = CreateFrame("Button", nil, listContent)
            button:SetSize(160, 44)
            button:SetHighlightTexture("Interface\\QuestFrame\\UI-QuestTitleHighlight", "ADD")
            button.text = button:CreateFontString(nil, "ARTWORK", "GameFontNormal")
            button.text:SetPoint("LEFT", 8, 6)
            button.text:SetWidth(140)
            button.text:SetJustifyH("LEFT")
            button.meta = button:CreateFontString(nil, "ARTWORK", "GameFontDisableSmall")
            button.meta:SetPoint("LEFT", 8, -10)
            button.meta:SetWidth(140)
            button.meta:SetJustifyH("LEFT")
            listButtons[index] = button
        end
        button:Show()
        button:SetPoint("TOPLEFT", 0, -y)
        button.text:SetText(note.title ~= "" and note.title or "Без названия")
        button.meta:SetText(date("%d.%m.%Y %H:%M", note.updatedAt or time()))
        button.noteId = note.id
        button:SetScript("OnClick", function(self)
            PersistEditor()
            for _, item in ipairs(GetNotesForScope()) do
                if item.id == self.noteId then
                    SelectNote(item)
                    break
                end
            end
            RefreshList()
        end)
        if note.id == selectedNoteId then
            button:LockHighlight()
        else
            button:UnlockHighlight()
        end
        y = y + 46
    end
    listContent:SetHeight(math.max(1, y))
end

local function RefreshTabs()
    if activeScope == "character" then
        tabCharacter:Disable()
        tabGeneral:Enable()
    else
        tabGeneral:Disable()
        tabCharacter:Enable()
    end
end

local function SetScope(scope)
    if activeScope == scope then return end
    PersistEditor()
    activeScope = scope
    selectedNoteId = nil
    SelectNote(nil)
    RefreshTabs()
    RefreshList()
end

local function OpenWindow()
    api.Load()
    activeScope = "character"
    selectedNoteId = nil
    SelectNote(nil)
    RefreshTabs()
    RefreshList()
    mainFrame:Show()
end

tabCharacter:SetScript("OnClick", function() SetScope("character") end)
tabGeneral:SetScript("OnClick", function() SetScope("general") end)
closeButton:SetScript("OnClick", function()
    PersistEditor()
    api.SaveNow()
    mainFrame:Hide()
end)

newButton:SetScript("OnClick", function()
    PersistEditor()
    local note = api.CreateNote(activeScope, "Новая заметка")
    SelectNote(note)
    RefreshList()
end)

deleteButton:SetScript("OnClick", function()
    if not selectedNoteId then return end
    api.DeleteNote(activeScope, selectedNoteId)
    selectedNoteId = nil
    SelectNote(nil)
    RefreshList()
end)

saveButton:SetScript("OnClick", function()
    PersistEditor()
    api.SaveNow()
end)

titleEdit:SetScript("OnEditFocusLost", PersistEditor)
bodyEdit:SetScript("OnEditFocusLost", PersistEditor)

local minimapButton = CreateFrame("Button", "PandaWOWBridgeNotesMinimapButton", Minimap)
minimapButton:SetSize(32, 32)
minimapButton:SetFrameStrata("MEDIUM")
minimapButton:SetNormalTexture("Interface\\Icons\\INV_Misc_Note_01")
minimapButton:SetHighlightTexture("Interface\\Minimap\\UI-Minimap-ZoomButton-Highlight")
minimapButton:SetPoint("TOPLEFT", Minimap, "TOPLEFT", 8, -8)
minimapButton:SetScript("OnClick", function()
    if mainFrame:IsShown() then
        PersistEditor()
        api.SaveNow()
        mainFrame:Hide()
    else
        OpenWindow()
    end
end)
minimapButton:SetScript("OnEnter", function(self)
    GameTooltip:SetOwner(self, "ANCHOR_LEFT")
    GameTooltip:SetText("PandaWOW Заметки")
    GameTooltip:Show()
end)
minimapButton:SetScript("OnLeave", function() GameTooltip:Hide() end)

SLASH_PANDAWOWNOTES1 = "/pwnotes"
SlashCmdList.PANDAWOWNOTES = function()
    if mainFrame:IsShown() then
        PersistEditor()
        api.SaveNow()
        mainFrame:Hide()
    else
        OpenWindow()
    end
end
