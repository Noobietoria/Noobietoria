using System;

namespace Noobietoria.Game;

/// <summary>Prelude Luau: dựng API kiểu Roblox (Instance, Vector3, Color3, task, game) trong sandbox.</summary>
public static class LuauPrelude
{
    /// <summary>
    /// Hợp đồng cầu noobluau: prelude nhận hàm host(json) và trả về (dispatch, spawn).
    /// dispatch(json) xử lý sự kiện từ host: init / heartbeat / touched.
    /// spawn(fn, parent) chạy một script với toàn bộ API bên dưới.
    /// </summary>
    public const string Source = SourceCore + "\n" + LuauServicesPrelude.Source + "\n" + SourceDispatch;

    private const string SourceCore = """
        -- Noobietoria prelude: API kiểu Roblox chạy trong sandbox Luau.
        -- Giao tiếp với host (Godot) bằng JSON: host(chuỗi) gửi đi, dispatch(chuỗi) nhận về.
        local host = ...
        -- Gán ở phần Service bên dưới: mọi Instance đều mặc định có GUID.
        local ensureGuid

        -- ================= JSON =================
        local escapes = { ['\\'] = '\\\\', ['"'] = '\\"', ['\n'] = '\\n', ['\r'] = '\\r', ['\t'] = '\\t' }
        local function quote(s)
            return '"' .. s:gsub('[%c\\"]', function(c)
                return escapes[c] or ('\\u%04x'):format(c:byte())
            end) .. '"'
        end

        local function encode(v)
            local t = type(v)
            if v == nil then return 'null' end
            if t == 'boolean' then return tostring(v) end
            if t == 'number' then
                if v ~= v or v == math.huge or v == -math.huge then return '0' end
                if v == math.floor(v) and math.abs(v) < 2 ^ 53 then return ('%d'):format(v) end
                return tostring(v)
            end
            if t == 'string' then return quote(v) end
            if t == 'table' then
                local n = 0
                for _ in ipairs(v) do n += 1 end
                if n > 0 and n == #v then
                    local parts = {}
                    for i = 1, #v do parts[i] = encode(v[i]) end
                    return '[' .. table.concat(parts, ',') .. ']'
                end
                local parts = {}
                for k, val in pairs(v) do
                    if type(k) == 'string' then parts[#parts + 1] = quote(k) .. ':' .. encode(val) end
                end
                return '{' .. table.concat(parts, ',') .. '}'
            end
            error('không encode được kiểu ' .. t)
        end

        local function decode(text)
            local pos = 1
            local len = #text
            local function skip()
                while pos <= len do
                    local c = text:sub(pos, pos)
                    if c == ' ' or c == '\\t' or c == '\\n' or c == '\\r' then pos += 1 else break end
                end
            end
            local function parse()
                skip()
                local c = text:sub(pos, pos)
                if c == '{' then
                    pos += 1
                    local obj = {}
                    skip()
                    if text:sub(pos, pos) == '}' then pos += 1 return obj end
                    while true do
                        skip()
                        local key = parse()
                        skip()
                        pos += 1 -- ':'
                        obj[key] = parse()
                        skip()
                        local d = text:sub(pos, pos)
                        pos += 1
                        if d == '}' then return obj end
                    end
                elseif c == '[' then
                    pos += 1
                    local arr = {}
                    skip()
                    if text:sub(pos, pos) == ']' then pos += 1 return arr end
                    while true do
                        arr[#arr + 1] = parse()
                        skip()
                        local d = text:sub(pos, pos)
                        pos += 1
                        if d == ']' then return arr end
                    end
                elseif c == '"' then
                    pos += 1
                    local buf = {}
                    while true do
                        local ch = text:sub(pos, pos)
                        pos += 1
                        if ch == '"' then break end
                        if ch == '\\' then
                            local e = text:sub(pos, pos)
                            pos += 1
                            if e == 'u' then
                                buf[#buf + 1] = utf8.char(tonumber(text:sub(pos, pos + 3), 16) or 63)
                                pos += 4
                            else
                                local simple = { n = '\n', t = '\t', r = '\r', b = '\b', f = '\f' }
                                buf[#buf + 1] = simple[e] or e
                            end
                        else
                            buf[#buf + 1] = ch
                        end
                    end
                    return table.concat(buf)
                elseif text:sub(pos, pos + 3) == 'true' then
                    pos += 4 return true
                elseif text:sub(pos, pos + 4) == 'false' then
                    pos += 5 return false
                elseif text:sub(pos, pos + 3) == 'null' then
                    pos += 4 return nil
                else
                    local num = text:match('^%-?%d+%.?%d*[eE]?[+-]?%d*', pos)
                    pos += #num
                    return tonumber(num)
                end
            end
            local value = parse()
            return value
        end

        -- ================= Vector3 / Color3 / CFrame =================
        local v3 = {}
        -- Vector3new phải khai báo trước các metamethod để chúng giữ tham chiếu local đúng.
        local function Vector3new(x, y, z) return setmetatable({ X = x or 0, Y = y or 0, Z = z or 0 }, v3) end
        v3.__index = function(t, k)
            if k == 'Magnitude' then return (t.X ^ 2 + t.Y ^ 2 + t.Z ^ 2) ^ 0.5 end
            if k == 'Unit' then
                local m = (t.X ^ 2 + t.Y ^ 2 + t.Z ^ 2) ^ 0.5
                return Vector3new(t.X / m, t.Y / m, t.Z / m)
            end
            return nil
        end
        v3.__add = function(a, b) return Vector3new(a.X + b.X, a.Y + b.Y, a.Z + b.Z) end
        v3.__sub = function(a, b) return Vector3new(a.X - b.X, a.Y - b.Y, a.Z - b.Z) end
        v3.__mul = function(a, b)
            if type(a) == 'number' then return Vector3new(a * b.X, a * b.Y, a * b.Z) end
            if type(b) == 'number' then return Vector3new(a.X * b, a.Y * b, a.Z * b) end
            return Vector3new(a.X * b.X, a.Y * b.Y, a.Z * b.Z)
        end
        v3.__div = function(a, b) return Vector3new(a.X / b, a.Y / b, a.Z / b) end
        v3.__unm = function(a) return Vector3new(-a.X, -a.Y, -a.Z) end
        v3.__eq = function(a, b) return a.X == b.X and a.Y == b.Y and a.Z == b.Z end
        v3.__tostring = function(a) return ('%.3f, %.3f, %.3f'):format(a.X, a.Y, a.Z) end

        local Vector3lib = setmetatable({ new = Vector3new }, {
            __call = function(_, x, y, z) return Vector3new(x, y, z) end,
        })

        local c3 = {}
        c3.__index = function(t, k)
            if k == 'R' then return t.R end
            if k == 'G' then return t.G end
            if k == 'B' then return t.B end
            return nil
        end
        c3.__eq = function(a, b) return a.R == b.R and a.G == b.G and a.B == b.B end
        c3.__tostring = function(t) return ('%.2f, %.2f, %.2f'):format(t.R, t.G, t.B) end

        local function Color3new(r, g, b) return setmetatable({ R = r or 0, G = g or 0, B = b or 0 }, c3) end
        local function color3FromHex(text)
            text = (text:gsub('#', ''))
            local n = tonumber(text, 16) or 0
            return Color3new(math.floor(n / 65536) % 256 / 255, math.floor(n / 256) % 256 / 255, n % 256 / 255)
        end
        local function color3ToHex(t)
            return ('#%02x%02x%02x'):format(
                math.max(0, math.min(255, math.floor(t.R * 255 + .5))),
                math.max(0, math.min(255, math.floor(t.G * 255 + .5))),
                math.max(0, math.min(255, math.floor(t.B * 255 + .5))))
        end
        local Color3lib = {
            new = function(r, g, b) return Color3new(r, g, b) end,
            fromRGB = function(r, g, b) return Color3new(r / 255, g / 255, b / 255) end,
            fromHex = color3FromHex,
        }

        -- ================= CFrame (vị trí + ma trận quay 3x3) =================
        local cfMeta
        local function cfNew(x, y, z)
            return setmetatable({
                X = x or 0, Y = y or 0, Z = z or 0,
                r00 = 1, r01 = 0, r02 = 0,
                r10 = 0, r11 = 1, r12 = 0,
                r20 = 0, r21 = 0, r22 = 1,
            }, cfMeta)
        end
        local function cfFromMatrix(pos, r00, r01, r02, r10, r11, r12, r20, r21, r22)
            local cf = cfNew(pos.X, pos.Y, pos.Z)
            cf.r00 = r00 cf.r01 = r01 cf.r02 = r02
            cf.r10 = r10 cf.r11 = r11 cf.r12 = r12
            cf.r20 = r20 cf.r21 = r21 cf.r22 = r22
            return cf
        end
        local function cfMul(a, b)
            if getmetatable(b) == v3 then
                return Vector3new(
                    a.r00 * b.X + a.r01 * b.Y + a.r02 * b.Z + a.X,
                    a.r10 * b.X + a.r11 * b.Y + a.r12 * b.Z + a.Y,
                    a.r20 * b.X + a.r21 * b.Y + a.r22 * b.Z + a.Z)
            end
            return cfFromMatrix(
                Vector3new(
                    a.X + a.r00 * b.X + a.r01 * b.Y + a.r02 * b.Z,
                    a.Y + a.r10 * b.X + a.r11 * b.Y + a.r12 * b.Z,
                    a.Z + a.r20 * b.X + a.r21 * b.Y + a.r22 * b.Z),
                a.r00 * b.r00 + a.r01 * b.r10 + a.r02 * b.r20,
                a.r00 * b.r01 + a.r01 * b.r11 + a.r02 * b.r21,
                a.r00 * b.r02 + a.r01 * b.r12 + a.r02 * b.r22,
                a.r10 * b.r00 + a.r11 * b.r10 + a.r12 * b.r20,
                a.r10 * b.r01 + a.r11 * b.r11 + a.r12 * b.r21,
                a.r10 * b.r02 + a.r11 * b.r12 + a.r12 * b.r22,
                a.r20 * b.r00 + a.r21 * b.r10 + a.r22 * b.r20,
                a.r20 * b.r01 + a.r21 * b.r11 + a.r22 * b.r21,
                a.r20 * b.r02 + a.r21 * b.r12 + a.r22 * b.r22)
        end
        cfMeta = {
            __index = function(cf, k)
                if k == 'Position' or k == 'p' then return Vector3new(cf.X, cf.Y, cf.Z) end
                if k == 'LookVector' then return Vector3new(-cf.r02, -cf.r12, -cf.r22) end
                if k == 'RightVector' then return Vector3new(cf.r00, cf.r10, cf.r20) end
                if k == 'UpVector' then return Vector3new(cf.r01, cf.r11, cf.r21) end
                return rawget(cf, k)
            end,
            __mul = function(a, b) return cfMul(a, b) end,
            __add = function(a, b)
                -- CFrame + Vector3: dời vị trí, giữ nguyên hướng quay.
                if getmetatable(b) == v3 then
                    return cfFromMatrix(
                        Vector3new(a.X + b.X, a.Y + b.Y, a.Z + b.Z),
                        a.r00, a.r01, a.r02, a.r10, a.r11, a.r12, a.r20, a.r21, a.r22)
                end
                error('không thể cộng CFrame với CFrame')
            end,
            __tostring = function(cf) return ('%g, %g, %g'):format(cf.X, cf.Y, cf.Z) end,
        }
        local CFramelib = setmetatable({
            new = function(a, b, c)
                if type(a) == 'table' and getmetatable(a) == v3 then return cfNew(a.X, a.Y, a.Z) end
                if type(a) == 'table' then return cfNew(a.X or 0, a.Y or 0, a.Z or 0) end
                return cfNew(a, b, c)
            end,
            fromEulerAnglesXYZ = function(rx, ry, rz) return CFramelib.Angles(rx, ry, rz) end,
            fromEulerAnglesYXZ = function(rx, ry, rz) return CFramelib.Angles(rx, ry, rz) end,
            Angles = function(rx, ry, rz)
                -- R = Rx * Ry * Rz (đúng thứ tự CFrame.Angles của Roblox)
                local ca, sa = math.cos(rx or 0), math.sin(rx or 0)
                local cb, sb = math.cos(ry or 0), math.sin(ry or 0)
                local cc, sc = math.cos(rz or 0), math.sin(rz or 0)
                return cfFromMatrix(Vector3new(0, 0, 0),
                    cb * cc, -cb * sc, sb,
                    sa * sb * cc + ca * sc, ca * cc - sa * sb * sc, -sa * cb,
                    -ca * sb * cc + sa * sc, sa * sb * sc + ca * cc, ca * cb)
            end,
            lookAt = function(from, to, upWorld)
                upWorld = upWorld or Vector3new(0, 1, 0)
                local f = Vector3new(to.X - from.X, to.Y - from.Y, to.Z - from.Z)
                local m = (f.X ^ 2 + f.Y ^ 2 + f.Z ^ 2) ^ 0.5
                if m < 1e-6 then return cfNew(from.X, from.Y, from.Z) end
                f = Vector3new(f.X / m, f.Y / m, f.Z / m)
                local back = Vector3new(-f.X, -f.Y, -f.Z)
                local right = Vector3new(
                    upWorld.Y * back.Z - upWorld.Z * back.Y,
                    upWorld.Z * back.X - upWorld.X * back.Z,
                    upWorld.X * back.Y - upWorld.Y * back.X)
                local rm = (right.X ^ 2 + right.Y ^ 2 + right.Z ^ 2) ^ 0.5
                if rm < 1e-6 then right = Vector3new(1, 0, 0) else right = Vector3new(right.X / rm, right.Y / rm, right.Z / rm) end
                local upv = Vector3new(
                    back.Y * right.Z - back.Z * right.Y,
                    back.Z * right.X - back.X * right.Z,
                    back.X * right.Y - back.Y * right.X)
                return cfFromMatrix(from,
                    right.X, upv.X, back.X,
                    right.Y, upv.Y, back.Y,
                    right.Z, upv.Z, back.Z)
            end,
            identity = function() return cfNew(0, 0, 0) end,
        }, {
            __call = function(_, a, b, c)
                if type(a) == 'table' and getmetatable(a) == v3 then return cfNew(a.X, a.Y, a.Z) end
                return cfNew(a, b, c)
            end,
        })

        -- ================= task =================
        local clock = 0
        local timers = {}
        local sendError -- khai báo trước, gán sau khi có Instance

        local function taskSpawn(fn, ...)
            local co = coroutine.create(fn)
            local ok, err = coroutine.resume(co, ...)
            if not ok and sendError then sendError(err) end
            return co
        end

        local task = {}
        function task.spawn(fn, ...) return taskSpawn(fn, ...) end
        function task.defer(fn, ...)
            local args = { ... }
            table.insert(timers, { wake = clock, co = coroutine.create(function() return fn(table.unpack(args)) end) })
        end
        function task.delay(t, fn, ...)
            local args = { ... }
            table.insert(timers, { wake = clock + t, co = coroutine.create(function() return fn(table.unpack(args)) end) })
        end
        function task.wait(t)
            table.insert(timers, { wake = clock + (t or 0.03), co = coroutine.running() })
            return coroutine.yield(clock)
        end

        local function pumpTimers()
            local due = {}
            for i = #timers, 1, -1 do
                if timers[i].wake <= clock then
                    due[#due + 1] = timers[i]
                    table.remove(timers, i)
                end
            end
            for _, timer in ipairs(due) do
                local ok, err = coroutine.resume(timer.co, clock)
                if not ok and sendError then sendError(err) end
            end
        end

        -- ================= Instance =================
        local refs = {}
        local nextId = 1000000
        local instMeta
        local workspace

        local function enc(v)
            local tv = type(v)
            if tv ~= 'table' then return v end
            local mv = getmetatable(v)
            if mv == v3 then return { v.X, v.Y, v.Z } end
            if mv == c3 then return color3ToHex(v) end
            if mv == cfMeta then return { v.X, v.Y, v.Z } end
            return v
        end

        local function send(msg) host(encode(msg)) end

        local function sendSet(inst, props)
            if rawget(inst, '__id') == nil then return end
            local out = {}
            for k, v in pairs(props) do out[k] = enc(v) end
            send({ t = 'set', id = rawget(inst, '__id'), props = out })
        end

        -- Yêu cầu tổng quát sang host và chờ trả lời (dùng cho Raycast...)
        local reqSeq = 0
        local reqPending = {}
        local function hostRequest(kind, args)
            local co = coroutine.running()
            if not co then return nil end
            reqSeq += 1
            local id = reqSeq
            reqPending[id] = co
            send({ t = 'req', reqId = id, kind = kind, args = enc(args or {}) })
            local okResp, val = coroutine.yield()
            reqPending[id] = nil
            if not okResp then return nil end
            return val
        end

        local function Signal()
            local fns = {}
            local sig = { }
            function sig:Connect(fn)
                fns[#fns + 1] = fn
                local conn = { Connected = true }
                function conn:Disconnect()
                    for i, f in ipairs(fns) do
                        if f == fn then table.remove(fns, i) break end
                    end
                end
                return conn
            end
            function sig:Fire(...)
                for _, fn in ipairs(fns) do taskSpawn(fn, ...) end
            end
            return sig
        end

        local function signal(inst, name)
            local s = rawget(inst, '__signals')[name]
            if not s then
                s = Signal()
                rawget(inst, '__signals')[name] = s
            end
            return s
        end

        local function removeFromParent(inst)
            local parent = rawget(inst, '__parent')
            if not parent then return end
            for i, child in ipairs(parent.__children) do
                if child == inst then table.remove(parent.__children, i) break end
            end
            rawset(inst, '__parent', nil)
        end

        local function createInstance(class, name)
            local inst = setmetatable({}, instMeta)
            rawset(inst, '__class', class)
            rawset(inst, '__props', {
                Name = name or class,
                Position = Vector3new(0, 0, 0),
                Size = Vector3new(4, 1, 2),
                Color = Color3new(.64, .64, .64),
                Transparency = 0,
                Anchored = true,
                CanCollide = true,
            })
            rawset(inst, '__children', {})
            rawset(inst, '__signals', {})
            return inst
        end

        local function destroyTree(inst)
            for _, child in ipairs(rawget(inst, '__children')) do destroyTree(child) end
            rawset(inst, '__children', {})
            local id = rawget(inst, '__id')
            if id then
                refs[id] = nil
                send({ t = 'destroy', id = id })
            end
        end

        local function findFirst(inst, name, recursive)
            for _, child in ipairs(rawget(inst, '__children')) do
                if rawget(child, '__props').Name == name then return child end
                if recursive then
                    local deep = findFirst(child, name, true)
                    if deep then return deep end
                end
            end
            return nil
        end

        local methods = {}
        function methods:FindFirstChild(name, recursive) return findFirst(self, name, recursive) end
        function methods:GetPropertyChangedSignal(prop)
            return signal(self, 'Changed:' .. tostring(prop))
        end
        function methods:WaitForChild(name, timeout)
            local deadline = clock + (timeout or 10)
            while true do
                local found = findFirst(self, name)
                if found then return found end
                if clock >= deadline then return nil end
                task.wait(0.03)
            end
        end
        function methods:GetChildren()
            local out = {}
            for _, child in ipairs(rawget(self, '__children')) do out[#out + 1] = child end
            return out
        end
        function methods:IsA(class)
            if class == 'BasePart' then return self.__class == 'Part' or self.__class == 'Seat' end
            return self.__class == class
        end
        function methods:GetFullName()
            local path = self.__props.Name
            local parent = rawget(self, '__parent')
            while parent do
                path = parent.__props.Name .. '.' .. path
                parent = parent.__parent
            end
            return path
        end
        function methods:Destroy()
            removeFromParent(self)
            destroyTree(self)
        end
        function methods:Raycast(origin, direction, params)
            local maxDist = 512
            if type(params) == 'number' then maxDist = params
            elseif type(params) == 'table' and params.MaxDistance then maxDist = params.MaxDistance end
            local res = hostRequest('raycast', {
                origin = { origin.X or 0, origin.Y or 0, origin.Z or 0 },
                direction = { direction.X or 0, direction.Y or 0, direction.Z or 0 },
                maxDist = maxDist,
            })
            if not res or not res.id then return nil end
            return {
                Instance = refs[res.id],
                Position = Vector3new(res.pos[1], res.pos[2], res.pos[3]),
                Normal = Vector3new(res.normal[1], res.normal[2], res.normal[3]),
                Distance = res.dist,
                Material = 'Plastic',
            }
        end
        function methods:Kill()
            local h = rawget(self, '__props').Humanoid
            if h then h.Health = 0 end
        end
        function methods:TakeDamage(amount)
            if rawget(self, '__class') ~= 'Humanoid' then return end
            if rawget(self, '__props').ForceField then return end
            self.Health = (rawget(self, '__props').Health or 100) - (amount or 0)
        end
        function methods:MoveTo(pos)
            local p = type(pos) == 'table' and pos or nil
            if not p then return end
            send({ t = 'teleport', pos = { p.X or p[1] or 0, p.Y or p[2] or 0, p.Z or p[3] or 0 } })
        end

        local eventNames = {
            Touched = true, Heartbeat = true, ChildAdded = true, PlayerAdded = true,
            Changed = true, TouchEnded = true, PlayerRemoving = true, Died = true,
            RenderStepped = true, Stepped = true, PreRender = true,
            PreSimulation = true, PostSimulation = true,
        }

        -- Humanoid chết thì hồi sinh: khai báo trước, gán sau khi có workspace/players.
        local respawnSoon

        instMeta = {
            __index = function(inst, k)
                if k == 'Parent' then return rawget(inst, '__parent') end
                if k == 'ClassName' then return rawget(inst, '__class') end
                if eventNames[k] then return signal(inst, k) end
                local method = methods[k]
                if method then return method end
                local value = rawget(inst, '__props')[k]
                if value ~= nil then return value end
                return findFirst(inst, k)
            end,
            __newindex = function(inst, k, value)
                if k == 'Parent' then
                    removeFromParent(inst)
                    rawset(inst, '__parent', value)
                    if value then
                        value.__children[#value.__children + 1] = inst
                        signal(value, 'ChildAdded'):Fire(inst)
                        sendSet(inst, { Parent = value.__props.Name })
                    end
                    return
                end
                if k == 'CFrame' then
                    if type(value) == 'table' and getmetatable(value) == cfMeta then
                        inst.__props.CFrame = value
                        inst.__props.Position = Vector3new(value.X, value.Y, value.Z)
                        sendSet(inst, {
                            Position = inst.__props.Position,
                            Basis = { value.r00, value.r01, value.r02, value.r10, value.r11, value.r12, value.r20, value.r21, value.r22 },
                        })
                    else
                        inst.__props.Position = value.Position or value
                        sendSet(inst, { Position = inst.__props.Position })
                    end
                    return
                end
                rawget(inst, '__props')[k] = value
                -- Sự kiện Changed kiểu Roblox.
                signal(inst, 'Changed'):Fire(k)
                local propSig = rawget(inst, '__signals')['Changed:' .. tostring(k)]
                if propSig then propSig:Fire() end
                -- Humanoid: phát hiện chết + đồng bộ WalkSpeed/JumpPower sang host.
                if rawget(inst, '__class') == 'Humanoid' then
                    if k == 'Health' then
                        if (value or 0) <= 0 and not rawget(inst, '__dead') then
                            rawset(inst, '__dead', true)
                            signal(inst, 'Died'):Fire()
                            if respawnSoon then respawnSoon(inst) end
                        end
                    elseif k == 'WalkSpeed' or k == 'JumpPower' then
                        local p = rawget(inst, '__props')
                        send({ t = 'humanoid', walkSpeed = p.WalkSpeed or 14, jumpPower = p.JumpPower or 22 })
                    end
                end
                sendSet(inst, { [k] = value })
            end,
        }

        local function InstanceNew(class, parent)
            local inst = createInstance(class)
            local id = nextId
            nextId += 1
            rawset(inst, '__id', id)
            refs[id] = inst
            local guid = ensureGuid(inst)
            if parent then
                rawset(inst, '__parent', parent)
                rawget(parent, '__children')[#parent.__children + 1] = inst
            end
            local props = {}
            for k, v in pairs(inst.__props) do props[k] = enc(v) end
            send({ t = 'create', id = id, class = class, guid = guid, props = props,
                parent = parent and parent.__props.Name or 'Workspace' })
            if parent then signal(parent, 'ChildAdded'):Fire(inst) end
            return inst
        end

        -- ================= game / dịch vụ =================
        local services = {}
        -- Được gọi cả dưới dạng getService('X') lẫn game:GetService('X') (có self).
        local function getService(a, b)
            local name = b or a
            if not services[name] then
                local inst = createInstance(name, name)
                services[name] = inst
            end
            return services[name]
        end

        local function newService(name, props)
            local inst = getService(name)
            for k, v in pairs(props or {}) do inst.__props[k] = v end
            return inst
        end

        local game = setmetatable({}, {
            __index = function(_, k)
                if k == 'GetService' then return getService end
                if k == 'Workspace' then return getService('Workspace') end
                if k == 'Players' then return getService('Players') end
                return getService(k)
            end,
        })

        workspace = getService('Workspace')

        -- ================= người chơi =================
        local playerName = 'Người chơi'
        local players = newService('Players')
        local function makeHumanoid()
            local h = createInstance('Humanoid', 'Humanoid')
            local p = rawget(h, '__props')
            p.Health = 100
            p.MaxHealth = 100
            p.WalkSpeed = 14
            p.JumpPower = 22
            return h
        end
        local function makePlayer(name)
            local inst = createInstance('Player', name)
            rawset(inst, '__parent', players)
            rawget(players, '__children')[#rawget(players, '__children') + 1] = inst
            local character = createInstance('Model', name .. 'Character')
            rawset(character, '__parent', inst)
            local humanoid = makeHumanoid()
            rawset(humanoid, '__parent', character)
            rawget(character, '__children')[#rawget(character, '__children') + 1] = humanoid
            rawget(character, '__props').Humanoid = humanoid
            rawget(inst, '__props').Character = character
            rawget(inst, '__props').Humanoid = humanoid
            return inst
        end
        rawget(players, '__props').LocalPlayer = makePlayer('LocalPlayer')
        local runService = newService('RunService')

        -- Chết thì hồi sinh về điểm spawn sau 2 giây.
        respawnSoon = function(humanoid)
            task.delay(2, function()
                rawget(humanoid, '__props').Health = rawget(humanoid, '__props').MaxHealth or 100
                rawset(humanoid, '__dead', false)
                local spawnPos
                for _, part in ipairs(rawget(workspace, '__children')) do
                    if rawget(part, '__props').Type == 'spawn' then
                        local p = rawget(part, '__props').Position
                        spawnPos = Vector3new(p.X, p.Y + 2, p.Z)
                        break
                    end
                end
                spawnPos = spawnPos or Vector3new(0, 3, 0)
                send({ t = 'teleport', pos = { spawnPos.X, spawnPos.Y, spawnPos.Z } })
            end)
        end

        local function printFn(...)
            local parts = {}
            for i = 1, select('#', ...) do parts[#parts + 1] = tostring((select(i, ...))) end
            send({ t = 'print', text = table.concat(parts, ' ') })
        end

        sendError = function(err) send({ t = 'error', text = tostring(err) }) end

        -- ================= API toàn cục cho script =================
        local apiGlobals = {
            game = game,
            workspace = workspace,
            Instance = { new = InstanceNew },
            Vector3 = Vector3lib,
            Color3 = Color3lib,
            CFrame = CFramelib,
            task = task,
            wait = task.wait,
            spawn = task.spawn,
            delay = task.delay,
            print = printFn,
            warn = function(...) local n = select('#', ...); send({ t = 'warn', text = n > 0 and tostring((...)) or '' }) end,
            shared = {},
            Enum = setmetatable({}, {
                __index = function(_, lib)
                    return setmetatable({}, {
                        __index = function(_, item) return tostring(lib) .. '.' .. tostring(item) end,
                    })
                end,
            }),
            Vector3int16 = Vector3lib,
        }
        """;

    private const string SourceDispatch = """
        -- ================= sự kiện từ host =================
        local function dispatch(text)
            local ok, msg = pcall(decode, text)
            if not ok then return end
            local ev = msg.ev
            if ev == 'init' then
                playerName = msg.player or playerName
                local localPlayer = rawget(players, '__props').LocalPlayer
                rawget(localPlayer, '__props').Name = playerName
                rawget(localPlayer, '__props').Character.__props.Name = playerName
                for _, part in ipairs(msg.parts or {}) do
                    local className = part.className or (part.type == 'truss' and 'TrussPart' or part.type == 'attachment' and 'Attachment' or 'Part')
                    local inst = createInstance(className, part.name)
                    rawset(inst, '__id', part.id)
                    if part.guid and part.guid ~= '' then rawset(inst, '__guid', part.guid) end
                    refs[part.id] = inst
                    local props = rawget(inst, '__props')
                    props.Name = part.name
                    props.Position = Vector3new(part.pos[1], part.pos[2], part.pos[3])
                    props.Size = Vector3new(part.size[1], part.size[2], part.size[3])
                    if part.orientation then props.Orientation = Vector3new(part.orientation[1], part.orientation[2], part.orientation[3]) end
                    props.Color = color3FromHex(part.color)
                    props.CanCollide = part.collide ~= false
                    props.Transparency = part.transparency or (part.type == 'water' and 0.45 or 0)
                    props.Shape = part.shape or 'Block'
                    props.ClimbSpeed = part.climbSpeed or 8
                    props.Type = part.type
                    rawset(inst, '__parent', workspace)
                    rawget(workspace, '__children')[#workspace.__children + 1] = inst
                    ensureGuid(inst)
                    registerNamed(inst)
                end
                for _, evDef in ipairs(msg.networkEvents or {}) do
                    netEvents[evDef.name] = true
                    local inst = createInstance('NetworkEvent', evDef.name)
                    if evDef.guid and evDef.guid ~= '' then rawset(inst, '__guid', evDef.guid) end
                    local par = getService(evDef.parent or 'ReplicatedStorage')
                    rawset(inst, '__parent', par)
                    rawget(par, '__children')[#rawget(par, '__children') + 1] = inst
                    ensureGuid(inst)
                    registerNamed(inst)
                end
                for _, mod in ipairs(msg.modules or {}) do
                    moduleSources[mod.name] = mod.source
                    local inst = createInstance('ModuleScript', mod.name)
                    rawget(inst, '__props').Source = mod.source
                    if mod.guid and mod.guid ~= '' then rawset(inst, '__guid', mod.guid) end
                    local par = getService(mod.parent or 'ReplicatedStorage')
                    rawset(inst, '__parent', par)
                    rawget(par, '__children')[#rawget(par, '__children') + 1] = inst
                    ensureGuid(inst)
                    registerNamed(inst)
                end
                for _, u in ipairs(msg.ui or {}) do
                    uiElements[u.name] = shallowCopy(u)
                end
                -- Người chơi cục bộ tham gia game (kiểu Roblox).
                signal(players, 'PlayerAdded'):Fire(rawget(players, '__props').LocalPlayer)
            elseif ev == 'heartbeat' then
                local dt = msg.dt or 0.016
                clock += dt
                pumpTimers()
                pumpTweens(dt)
                signal(runService, 'Heartbeat'):Fire(dt)
                signal(runService, 'RenderStepped'):Fire(dt)
                signal(runService, 'PreSimulation'):Fire(dt)
                signal(runService, 'PostSimulation'):Fire(dt)
            elseif ev == 'touched' then
                local inst = refs[msg.id]
                if inst then
                    local hit = rawget(rawget(players, '__props').LocalPlayer, '__props').Character
                    signal(inst, 'Touched'):Fire(hit)
                end
            elseif ev == 'touch_ended' then
                local inst = refs[msg.id]
                if inst then
                    local hit = rawget(rawget(players, '__props').LocalPlayer, '__props').Character
                    signal(inst, 'TouchEnded'):Fire(hit)
                end
            elseif ev == 'player_joined' then
                local name = tostring(msg.name or 'Player')
                local existing = PlayerService and PlayerService.GetPlayer and PlayerService.GetPlayer(name) or nil
                if not existing then
                    local p = makePlayer(name)
                    ensureGuid(p)
                    registerNamed(p)
                    signal(players, 'PlayerAdded'):Fire(p)
                end
            elseif ev == 'player_left' then
                local name = tostring(msg.name or '')
                for _, p in ipairs(rawget(players, '__children')) do
                    if rawget(p, '__props').Name == name then
                        signal(players, 'PlayerRemoving'):Fire(p)
                        removeFromParent(p)
                        break
                    end
                end
            elseif ev == 'prompt_trigger' then
                local cb = prTrig[msg.id]
                if cb then taskSpawn(cb) end
            elseif ev == 'prompt_enter' then
                local cb = prEnter[msg.id]
                if cb then taskSpawn(cb) end
            elseif ev == 'prompt_exit' then
                local cb = prExit[msg.id]
                if cb then taskSpawn(cb) end
            elseif ev == 'req_reply' then
                local co = reqPending[msg.reqId]
                if co then
                    reqPending[msg.reqId] = nil
                    local ok2, err2 = coroutine.resume(co, msg.ok == true, msg.value)
                    if not ok2 and sendError then sendError(err2) end
                end
            elseif ev == 'ui_click' then
                local cb = uiClickCbs[msg.name]
                if cb then taskSpawn(cb) end
            elseif ev == 'ui_text' then
                if uiElements[msg.name] then uiElements[msg.name].Text = msg.text or '' end
                local cb = uiChangeCbs[msg.name]
                if cb then taskSpawn(cb, msg.text or '') end
            elseif ev == 'key_down' then
                local k = tostring(msg.key or ''):upper()
                keysDown[k] = true
                if keyDownCbs[k] then taskSpawn(keyDownCbs[k], k) end
                if InputService.InputBegan then InputService.InputBegan:Fire({ KeyCode = k }) end
                for _, act in pairs(actionCbs) do
                    for _, ak in ipairs(act.keys) do
                        if tostring(ak):upper() == k then taskSpawn(act.cb, k, true) end
                    end
                end
            elseif ev == 'key_up' then
                local k = tostring(msg.key or ''):upper()
                keysDown[k] = false
                if keyUpCbs[k] then taskSpawn(keyUpCbs[k], k) end
                if InputService.InputEnded then InputService.InputEnded:Fire({ KeyCode = k }) end
            elseif ev == 'mouse_click' then
                local cb = mouseClickCbs[msg.button or 'Left']
                if cb then taskSpawn(cb, msg.x or 0, msg.y or 0) end
            elseif ev == 'mouse_move' then
                mousePos = { msg.x or 0, msg.y or 0 }
                for _, cb in pairs(mouseMoveCbs) do taskSpawn(cb, msg.x or 0, msg.y or 0) end
            elseif ev == 'mouse_down' then
                mouseButtons[msg.button or 'Left'] = true
            elseif ev == 'mouse_up' then
                mouseButtons[msg.button or 'Left'] = nil
            elseif ev == 'svc_reply' then
                local co = svcPending[msg.reqId]
                if co then
                    svcPending[msg.reqId] = nil
                    local ok2, err2 = coroutine.resume(co, msg.ok == true, msg.value, msg.error)
                    if not ok2 and sendError then sendError(err2) end
                end
            end
        end

        -- ================= chạy script =================
        local function spawn(fn, parentName)
            local parentInst = workspace
            if parentName and parentName ~= '' then
                parentInst = findFirst(workspace, parentName, true) or findFirst(players, parentName, true) or workspace
            end
            local scriptInst = createInstance('Script')
            rawset(scriptInst, '__parent', parentInst)
            rawget(parentInst, '__children')[#parentInst.__children + 1] = scriptInst
            local ok, env = pcall(getfenv, fn)
            if ok and type(env) == 'table' then
                rawset(env, 'script', scriptInst)
                for k, v in pairs(apiGlobals) do rawset(env, k, v) end
            end
            taskSpawn(fn)
        end

        return dispatch, spawn
        """;
}
