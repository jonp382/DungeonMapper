-- the tests' sample addon: says it started, using the string, table and
-- math libraries, and counts map changes
local dm = ...

local n = { 3, 1, 2 }
table.sort(n)
dm.status("sample started: " .. table.concat(n, ",") .. " " .. string.match("abc123", "%d+")
  .. " " .. math.floor(2.7) .. " on " .. dm.app_version)

local heard = 0
dm.on("map_changed", function() heard = heard + 1 end)
dm.on("stop", function() dm.status("sample stopped after " .. heard .. " map changes") end)
