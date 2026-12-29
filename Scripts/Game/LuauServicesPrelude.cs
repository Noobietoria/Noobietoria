namespace Noobietoria.Game;

/// <summary>
/// Toàn bộ các Service theo tài liệu Noobietoria Studio (fetch/api.md & fetch/instance.md).
/// Được nối vào LuauPrelude ngay sau khi khởi tạo Instance, game, workspace, task, Signal.
/// </summary>
public static class LuauServicesPrelude
{
    public const string Source = """
        -- ================= Cầu gọi Backend (WorldServicesDO SQLite) =================
        local svcSeq = 0
        local svcPending = {}
        local function callService(service, op, args)
            local co = coroutine.running()
            if not co then
                sendError('Service ' .. service .. '.' .. op .. ' phải chạy bên trong script/coroutine')
                return nil
            end
            svcSeq += 1
            local id = svcSeq
            svcPending[id] = co
            send({ t = 'svc', reqId = id, service = service, op = op, args = enc(args or {}) })
            local okResp, val, errMsg = coroutine.yield()
            if not okResp then
                sendError(service .. '.' .. op .. ': ' .. tostring(errMsg or 'Lỗi backend'))
                return nil
            end
            return val
        end

        -- ================= Helper chung cho Noobietoria Services =================
        local guidSeq = 1
        local guidMap = {}
        local nameMap = {}
        local moduleCache = {}
        local moduleSources = {}
        local function makeGuid()
            guidSeq += 1
            return ('nb-%06d'):format(guidSeq)
        end
        -- Gán vào biến local đã khai báo ở phần Core để Instance.new cũng dùng được.
        ensureGuid = function(inst)
            local g = rawget(inst, '__guid')
            if not g or g == '' then
                g = makeGuid()
                rawset(inst, '__guid', g)
            end
            guidMap[g] = inst
            return g
        end
        local function registerNamed(inst)
            local n = rawget(inst, '__props').Name
            if not n or n == '' then return end
            nameMap[n] = nameMap[n] or {}
            local list = nameMap[n]
            for _, x in ipairs(list) do if x == inst then return end end
            list[#list + 1] = inst
        end
        local function unregisterNamed(inst)
            local g = rawget(inst, '__guid')
            if g then guidMap[g] = nil end
            local n = rawget(inst, '__props').Name
            local list = n and nameMap[n]
            if list then
                for i = #list, 1, -1 do
                    if list[i] == inst then table.remove(list, i) end
                end
            end
        end
        local function resolveInst(ref, index)
            if type(ref) == 'table' then return ref end
            if type(ref) ~= 'string' then return nil end
            if guidMap[ref] then return guidMap[ref] end
            local list = nameMap[ref]
            if list and list[index or 1] then return list[index or 1] end
            return findFirst(workspace, ref, true)
                or findFirst(getService('ReplicatedStorage'), ref, true)
                or findFirst(getService('ServerStorage'), ref, true)
                or findFirst(getService('StarterPlayerScripts'), ref, true)
        end
        local function toVec3(v)
            if type(v) ~= 'table' then return Vector3new(0, 0, 0) end
            if v.X ~= nil then return Vector3new(v.X, v.Y or 0, v.Z or 0) end
            return Vector3new(v[1] or 0, v[2] or 0, v[3] or 0)
        end
        local function toColor3(c)
            if type(c) == 'string' then return color3FromHex(c) end
            if type(c) == 'table' then
                if c.R ~= nil then return Color3new(c.R, c.G or 0, c.B or 0) end
                return Color3new((c[1] or 255) / (c[1] and c[1] > 1 and 255 or 1), (c[2] or 255) / (c[2] and c[2] > 1 and 255 or 1), (c[3] or 255) / (c[3] and c[3] > 1 and 255 or 1))
            end
            return Color3new(1, 1, 1)
        end
        local function shallowCopy(t)
            local out = {}
            for k, v in pairs(t or {}) do out[k] = v end
            return out
        end

        -- ================= Easing & TweenService =================
        local function ease(u, style, dir)
            u = math.max(0, math.min(1, u))
            local function f(x)
                if style == 'Quad' then return x * x end
                if style == 'Cubic' then return x * x * x end
                if style == 'Quart' then return x * x * x * x end
                if style == 'Sine' then return 1 - math.cos(x * math.pi * 0.5) end
                if style == 'Exponential' then return x == 0 and 0 or 2 ^ (10 * (x - 1)) end
                if style == 'Back' then return 2.70158 * x * x * x - 1.70158 * x * x end
                if style == 'Elastic' then
                    if x == 0 or x == 1 then return x end
                    return 2 ^ (10 * (x - 1)) * math.sin((x - 0.075) * (2 * math.pi) / 0.3)
                end
                if style == 'Bounce' then
                    local b = 0
                    local n, d, s = 7.5625, 2.75, 0
                    if x < 1 / d then b = n * x * x
                    elseif x < 2 / d then x -= 1.5 / d b = n * x * x + s
                    elseif x < 2.5 / d then x -= 2.25 / d b = n * x * x + s * 2
                    else x -= 2.625 / d b = n * x * x + s * 2.5 end
                    return b
                end
                return x
            end
            if dir == 'In' then return f(u) end
            if dir == 'InOut' then return u < 0.5 and f(u * 2) * 0.5 or 1 - f((1 - u) * 2) * 0.5 end
            return 1 - f(1 - u)
        end

        local activeTweens = {}
        local TweenService = {}
        function TweenService.Move(instRef, endPos, duration, dir, style, loop, rgba)
            local inst = resolveInst(instRef)
            if not inst then return false end
            local startPos = rawget(inst, '__props').Position or Vector3new(0, 0, 0)
            local targetPos = toVec3(endPos)
            local startCol = rawget(inst, '__props').Color or Color3new(1, 1, 1)
            local targetCol = rgba and toColor3(rgba) or nil
            activeTweens[inst] = {
                inst = inst, startPos = startPos, endPos = targetPos,
                startCol = startCol, endCol = targetCol,
                t = 0, duration = math.max(0.01, duration or 1),
                dir = dir or 'Out', style = style or 'Linear',
                loop = loop == true, paused = false, reversed = false,
            }
            return true
        end
        function TweenService.Stop(instRef) local i = resolveInst(instRef) if i then activeTweens[i] = nil end end
        function TweenService.Pause(instRef) local i = resolveInst(instRef) if i and activeTweens[i] then activeTweens[i].paused = true end end
        function TweenService.Resume(instRef) local i = resolveInst(instRef) if i and activeTweens[i] then activeTweens[i].paused = false end end
        function TweenService.Back(instRef)
            local i = resolveInst(instRef)
            local tw = i and activeTweens[i]
            if tw then tw.reversed = not tw.reversed end
        end

        -- TweenService:Create kiểu Roblox (TweenInfo + bảng property bất kỳ).
        local complexTweens = {}
        local function lerpComponent(from, to, e)
            return from + (to - from) * e
        end
        function TweenService.Create(a, b, c, d)
            -- Hỗ trợ cả gọi kiểu Roblox TweenService:Create(inst, info, props) lẫn dấu chấm.
            local instRef, tweenInfo, props
            if a == TweenService then instRef, tweenInfo, props = b, c, d
            else instRef, tweenInfo, props = a, b, c end
            local inst = resolveInst(instRef)
            if not inst or type(inst) ~= 'table' or rawget(inst, '__props') == nil then return nil end
            local info = type(tweenInfo) == 'table' and tweenInfo or {}
            local tw = {
                inst = inst,
                props = {},
                t = -(info.DelayTime or 0),
                duration = math.max(0.01, info.Time or 1),
                style = info.EasingStyle or 'Quad',
                dir = info.EasingDirection or 'Out',
                repeatCount = info.RepeatCount or 0,
                reverses = info.Reverses == true,
                done = 0, playing = false, cancelled = false, reversed = false,
            }
            tw.Completed = Signal()
            for k, target in pairs(props or {}) do
                local from = rawget(inst, '__props')[k]
                if from == nil then from = target end
                local kind = 'num'
                if type(from) == 'table' and from.R ~= nil and type(target) == 'table' then kind = 'color'
                elseif type(from) == 'table' and from.X ~= nil and type(target) == 'table' then kind = 'vec' end
                tw.props[k] = { from = from, to = target, kind = kind }
            end
            local handle = {}
            handle.Completed = tw.Completed
            function handle:Play()
                tw.playing = true
                complexTweens[tw] = true
            end
            function handle:Cancel() tw.cancelled = true complexTweens[tw] = nil end
            function handle:Pause() tw.playing = false end
            function handle:Resume() tw.playing = true end
            function handle:AdjustSpeed(s) tw.duration = math.max(0.01, tw.duration / (s or 1)) end
            return handle
        end
        local function pumpComplexTweens(dt)
            for tw in pairs(complexTweens) do
                if tw.playing and not tw.cancelled then
                    tw.t += dt
                    if tw.t >= tw.duration then
                        local u = 1
                        local e = ease(u, tw.style, tw.dir)
                        for k, def in pairs(tw.props) do
                            local val = def.to
                            if def.kind == 'vec' then
                                val = Vector3new(
                                    lerpComponent(def.from.X, def.to.X, e),
                                    lerpComponent(def.from.Y or 0, def.to.Y or 0, e),
                                    lerpComponent(def.from.Z or 0, def.to.Z or 0, e))
                            elseif def.kind == 'color' then
                                val = Color3new(
                                    lerpComponent(def.from.R, def.to.R, e),
                                    lerpComponent(def.from.G or 0, def.to.G or 0, e),
                                    lerpComponent(def.from.B or 0, def.to.B or 0, e))
                            elseif type(def.to) == 'number' then
                                val = lerpComponent(def.from or 0, def.to, e)
                            end
                            rawget(tw.inst, '__props')[k] = val
                            sendSet(tw.inst, { [k] = val })
                        end
                        tw.done += 1
                        if tw.reverses and tw.done <= tw.repeatCount then
                            -- đảo chiều: đổi from/to rồi chơi lại
                            for k, def in pairs(tw.props) do def.from, def.to = def.to, def.from end
                            tw.t = 0
                        elseif tw.repeatCount > 0 and tw.done <= tw.repeatCount then
                            tw.t = 0
                        else
                            complexTweens[tw] = nil
                            tw.playing = false
                            tw.Completed:Fire('Completed')
                        end
                    elseif tw.t >= 0 then
                        local e = ease(math.max(0, math.min(1, tw.t / tw.duration)), tw.style, tw.dir)
                        for k, def in pairs(tw.props) do
                            local val
                            if def.kind == 'vec' then
                                val = Vector3new(
                                    lerpComponent(def.from.X, def.to.X, e),
                                    lerpComponent(def.from.Y or 0, def.to.Y or 0, e),
                                    lerpComponent(def.from.Z or 0, def.to.Z or 0, e))
                            elseif def.kind == 'color' then
                                val = Color3new(
                                    lerpComponent(def.from.R, def.to.R, e),
                                    lerpComponent(def.from.G or 0, def.to.G or 0, e),
                                    lerpComponent(def.from.B or 0, def.to.B or 0, e))
                            elseif type(def.to) == 'number' then
                                val = lerpComponent(def.from or 0, def.to, e)
                            else
                                val = def.to
                            end
                            rawget(tw.inst, '__props')[k] = val
                            sendSet(tw.inst, { [k] = val })
                        end
                    end
                end
            end
        end
        local TweenInfo = {}
        function TweenInfo.new(time, easingStyle, easingDirection, repeatCount, reverses, delayTime)
            return {
                Time = time or 1,
                EasingStyle = easingStyle or 'Quad',
                EasingDirection = easingDirection or 'Out',
                RepeatCount = repeatCount or 0,
                Reverses = reverses == true,
                DelayTime = delayTime or 0,
            }
        end

        local function pumpTweens(dt)
            for inst, tw in pairs(activeTweens) do
                if not tw.paused then
                    tw.t += tw.reversed and -dt or dt
                    local u = math.max(0, math.min(1, tw.t / tw.duration))
                    local e = ease(u, tw.style, tw.dir)
                    local pos = tw.startPos + (tw.endPos - tw.startPos) * e
                    rawget(inst, '__props').Position = pos
                    local props = { Position = pos }
                    if tw.endCol then
                        local c = Color3new(
                            tw.startCol.R + (tw.endCol.R - tw.startCol.R) * e,
                            tw.startCol.G + (tw.endCol.G - tw.startCol.G) * e,
                            tw.startCol.B + (tw.endCol.B - tw.startCol.B) * e)
                        rawget(inst, '__props').Color = c
                        props.Color = c
                    end
                    sendSet(inst, props)
                    if (tw.t >= tw.duration and not tw.reversed) or (tw.t <= 0 and tw.reversed) then
                        if tw.loop then tw.reversed = not tw.reversed else activeTweens[inst] = nil end
                    end
                end
            end
            pumpComplexTweens(dt)
        end

        -- ================= InstanceService =================
        local InstanceService = {}
        -- Mở rộng CFrame trong props thành Position + Basis để host áp cả hướng quay.
        local function expandCFrameProps(props)
            local out = {}
            for k, v in pairs(props or {}) do
                if k == 'CFrame' and type(v) == 'table' and getmetatable(v) == cfMeta then
                    out.Position = Vector3new(v.X, v.Y, v.Z)
                    out.Basis = { v.r00, v.r01, v.r02, v.r10, v.r11, v.r12, v.r20, v.r21, v.r22 }
                else
                    out[k] = v
                end
            end
            return out
        end
        function InstanceService.Create(name, className, parentRef, props)
            local parent = (type(parentRef) == 'string' and getService(parentRef)) or resolveInst(parentRef) or workspace
            local inst = InstanceNew(className or 'Part', parent)
            local p = rawget(inst, '__props')
            p.Name = name or className or 'Instance'
            props = expandCFrameProps(props)
            if type(props) == 'table' then
                for k, v in pairs(props) do
                    if k == 'Position' or k == 'Size' or k == 'Orientation' then p[k] = toVec3(v)
                    elseif k == 'Color' or k == 'TextColor3' or k == 'ImageColor3' then p[k] = toColor3(v)
                    else p[k] = v end
                end
                if className == 'ModuleScript' and props.Source then
                    moduleSources[p.Name] = props.Source
                    moduleSources[ensureGuid(inst)] = props.Source
                end
            end
            ensureGuid(inst)
            registerNamed(inst)
            sendSet(inst, p)
            return inst
        end
        function InstanceService.Destroy(name, index)
            local inst = resolveInst(name, index)
            if not inst then return false end
            unregisterNamed(inst)
            inst:Destroy()
            return true
        end
        function InstanceService.DestroyByGUID(guid)
            local inst = guidMap[guid]
            if not inst then return false end
            unregisterNamed(inst)
            inst:Destroy()
            return true
        end
        function InstanceService.GetGUID(name, index)
            local inst = resolveInst(name, index)
            return inst and ensureGuid(inst) or nil
        end
        function InstanceService.GetGUIDs(name)
            local out = {}
            for _, inst in ipairs(nameMap[name] or {}) do out[#out + 1] = ensureGuid(inst) end
            return out
        end
        function InstanceService.GetByGUID(guid) return guidMap[guid] end
        function InstanceService.Move(name, pos, index)
            local inst = resolveInst(name, index)
            if not inst then return false end
            inst.Position = toVec3(pos)
            return true
        end
        function InstanceService.MoveByGUID(guid, pos)
            local inst = guidMap[guid]
            if not inst then return false end
            inst.Position = toVec3(pos)
            return true
        end
        function InstanceService.SetEnabled(name, enabled, index)
            local inst = resolveInst(name, index)
            if not inst then return false end
            rawget(inst, '__props').Enabled = enabled == true
            return true
        end
        function InstanceService.IsEnabled(name, index)
            local inst = resolveInst(name, index)
            return inst and rawget(inst, '__props').Enabled ~= false or false
        end
        local function loadModule(key, src)
            if moduleCache[key] ~= nil then return moduleCache[key] end
            if type(src) ~= 'string' or src == '' then error('ModuleScript không có mã nguồn: ' .. tostring(key)) end
            local fn, err = loadstring(src, '=' .. tostring(key))
            if not fn then error('Lỗi cú pháp module ' .. tostring(key) .. ': ' .. tostring(err)) end
            local ok, env = pcall(getfenv, fn)
            if ok and type(env) == 'table' then
                for k, v in pairs(apiGlobals) do rawset(env, k, v) end
            end
            local result = fn()
            moduleCache[key] = result
            return result
        end
        function InstanceService.require(name, index)
            local inst = resolveInst(name, index)
            local key = inst and ensureGuid(inst) or name
            local src = (inst and rawget(inst, '__props').Source) or moduleSources[name]
            return loadModule(key, src)
        end
        function InstanceService.requireByGUID(guid)
            local inst = guidMap[guid]
            return loadModule(guid, (inst and rawget(inst, '__props').Source) or moduleSources[guid])
        end

        -- ================= AccessoryService =================
        local AccessoryService = function(targetName, targetType, idsCsv)
            if not targetName or not targetType or not idsCsv then
                sendError('AccessoryService: tham số không được nil')
                return
            end
            send({ t = 'accessory', target = tostring(targetName), targetType = tostring(targetType), ids = tostring(idsCsv) })
        end

        -- ================= AudioService / AudioCService / SoundEffectService =================
        local AudioService = {}
        local audios = {}
        function AudioService.New(name, id) audios[name] = { id = id, volume = 1, loop = false, playing = true } send({ t = 'audio', op = 'new', name = name, id = tostring(id or '') }) end
        function AudioService.Stop(name) if audios[name] then audios[name].playing = false end send({ t = 'audio', op = 'stop', name = name }) end
        function AudioService.Resume(name) if audios[name] then audios[name].playing = true end send({ t = 'audio', op = 'resume', name = name }) end
        function AudioService.Pause(name) if audios[name] then audios[name].playing = false end send({ t = 'audio', op = 'pause', name = name }) end
        function AudioService.SetVolume(name, vol) if audios[name] then audios[name].volume = vol end send({ t = 'audio', op = 'volume', name = name, volume = vol or 1 }) end
        function AudioService.Change(name, id) if audios[name] then audios[name].id = id end send({ t = 'audio', op = 'change', name = name, id = tostring(id or '') }) end
        function AudioService.Loop(name, b) if audios[name] then audios[name].loop = b == true end send({ t = 'audio', op = 'loop', name = name, loop = b == true }) end

        local SoundEffectService = {}
        function SoundEffectService.Play(id, pos, vol, rolloff) send({ t = 'sfx', op = 'play', id = tostring(id), pos = enc(toVec3(pos)), volume = vol or 1, rolloff = rolloff or 50 }) end
        function SoundEffectService.PlayOn(id, instRef, vol, rolloff)
            local inst = resolveInst(instRef)
            local pos = inst and rawget(inst, '__props').Position or Vector3new(0, 0, 0)
            SoundEffectService.Play(id, pos, vol, rolloff)
        end
        function SoundEffectService.Stop(id) send({ t = 'sfx', op = 'stop', id = tostring(id) }) end
        function SoundEffectService.SetVolume(id, vol) send({ t = 'sfx', op = 'volume', id = tostring(id), volume = vol or 1 }) end
        function SoundEffectService.Preload(id) return true end
        function SoundEffectService.Release(id) return true end

        -- ================= DataStoreService (WorldServicesDO SQLite) =================
        local dsSessions = {}
        local DataStoreService = {}
        function DataStoreService.Init(sessionId) dsSessions[sessionId] = true return true end
        function DataStoreService.Close(sessionId) dsSessions[sessionId] = nil return true end
        function DataStoreService.Insert(sessionId, key, val)
            return callService('DataStoreService', 'set', { store = sessionId or 'default', key = key, value = val })
        end
        function DataStoreService.Get(sessionId, key)
            return callService('DataStoreService', 'get', { store = sessionId or 'default', key = key })
        end
        function DataStoreService.GetKeys(sessionId)
            return callService('DataStoreService', 'keys', { store = sessionId or 'default' }) or {}
        end
        function DataStoreService.Delete(sessionId, key)
            return callService('DataStoreService', 'delete', { store = sessionId or 'default', key = key })
        end
        local function makeStore(name, scope)
            local full = tostring(name) .. ':' .. tostring(scope or 'global')
            return {
                GetAsync = function(_, k) return callService('DataStoreService', 'get', { store = full, key = k }) end,
                SetAsync = function(_, k, v) return callService('DataStoreService', 'set', { store = full, key = k, value = v }) end,
                UpdateAsync = function(_, k, fn)
                    local cur = callService('DataStoreService', 'get', { store = full, key = k })
                    local nv = fn(cur)
                    callService('DataStoreService', 'set', { store = full, key = k, value = nv })
                    return nv
                end,
                RemoveAsync = function(_, k)
                    local old = callService('DataStoreService', 'get', { store = full, key = k })
                    callService('DataStoreService', 'delete', { store = full, key = k })
                    return old
                end,
            }
        end
        function DataStoreService:GetDataStore(name, scope) return makeStore(name, scope) end
        function DataStoreService:GetOrderedDataStore(name, scope) return makeStore('ordered:' .. tostring(name), scope) end
        function DataStoreService:GetRequestBudgetForRequestType() return 100 end

        -- ================= PlayerService =================
        local PlayerService = {}
        function PlayerService.GetPlayers() return players:GetChildren() end
        function PlayerService.GetPlayer(username)
            for _, p in ipairs(players:GetChildren()) do
                if rawget(p, '__props').Name == username then return p end
            end
            return nil
        end
        function PlayerService.GetPlayerName() return playerName end
        function PlayerService.GetPlayerCountry() return 'VN' end
        function PlayerService.GetPlayerAvatar() return '' end
        function PlayerService.GetPlayerAvatarUrl() return '' end
        function PlayerService.GetPlayerThumbnail() return '' end
        function PlayerService.GetPlayerThumbnailUrl() return '' end
        function PlayerService.GetPlayerCharacter() return rawget(rawget(players, '__props').LocalPlayer, '__props').Character end
        function PlayerService.GetPlayerCharacterUrl() return '' end
        function PlayerService.GetCoors() return { 0, 0, 0 } end
        function PlayerService.Teleport(username, coords) send({ t = 'teleport', target = username, pos = enc(toVec3(coords)) }) end

        -- ================= HttpService =================
        local httpPrepared = {}
        local HttpService = {}
        function HttpService.Prepare(id, method, url, headers, body, contentType)
            httpPrepared[id] = { method = method, url = url, headers = headers or {}, body = body, contentType = contentType }
            return true
        end
        function HttpService.Request(id)
            local req = httpPrepared[id]
            if not req then return { ok = false, status = 0, body = '' } end
            send({ t = 'warn', text = 'HttpService bị giới hạn trong sandbox local: ' .. tostring(req.url) })
            return { ok = false, status = 403, body = 'sandbox_blocked' }
        end
        function HttpService.Release(id) httpPrepared[id] = nil end

        -- ================= UIService =================
        local uiElements = {}
        local uiClickCbs, uiChangeCbs = {}, {}
        local UIService = {}
        function UIService.Create(name, uiType, parent, props)
            local p = shallowCopy(props)
            p.Name = name
            p.Type = uiType or 'Frame'
            p.Parent = parent or 'ScreenGui'
            uiElements[name] = p
            send({ t = 'ui', op = 'create', name = name, uiType = p.Type, parent = p.Parent, props = enc(p) })
            return p
        end
        function UIService.Destroy(name)
            uiElements[name] = nil uiClickCbs[name] = nil uiChangeCbs[name] = nil
            send({ t = 'ui', op = 'destroy', name = name })
        end
        function UIService.SetProperty(name, prop, val)
            if uiElements[name] then uiElements[name][prop] = val end
            send({ t = 'ui', op = 'set', name = name, prop = prop, value = enc(val) })
        end
        function UIService.GetProperty(name, prop) return uiElements[name] and uiElements[name][prop] or nil end
        function UIService.SetVisible(name, vis) UIService.SetProperty(name, 'Visible', vis == true) end
        -- Nội suy một giá trị UI: số, toạ độ {x, y} / {X, Y}, màu {R, G, B} hoặc mã #rrggbb.
        local function uiLerpValue(from, target, e)
            if type(target) == 'number' and type(from) == 'number' then
                return from + (target - from) * e
            end
            if type(target) == 'table' and type(from) == 'table' then
                local fx, fy = from[1] or from.X or from.x, from[2] or from.Y or from.y
                local tx, ty = target[1] or target.X or target.x, target[2] or target.Y or target.y
                if type(fx) == 'number' and type(fy) == 'number' and type(tx) == 'number' and type(ty) == 'number' then
                    return { fx + (tx - fx) * e, fy + (ty - fy) * e }
                end
                local fr, fg, fb = from.R or from[1], from.G or from[2], from.B or from[3]
                local tr, tg, tb = target.R or target[1], target.G or target[2], target.B or target[3]
                if type(fr) == 'number' and type(fg) == 'number' and type(fb) == 'number'
                    and type(tr) == 'number' and type(tg) == 'number' and type(tb) == 'number' then
                    return { fr + (tr - fr) * e, fg + (tg - fg) * e, fb + (tb - fb) * e }
                end
            end
            if type(target) == 'string' and type(from) == 'string'
                and #target == 7 and #from == 7 and target:sub(1, 1) == '#' and from:sub(1, 1) == '#' then
                local function ch(s, i) return tonumber(s:sub(i, i + 1), 16) or 0 end
                local r = math.floor(ch(from, 2) + (ch(target, 2) - ch(from, 2)) * e + 0.5)
                local g = math.floor(ch(from, 4) + (ch(target, 4) - ch(from, 4)) * e + 0.5)
                local b = math.floor(ch(from, 6) + (ch(target, 6) - ch(from, 6)) * e + 0.5)
                return string.format('#%02x%02x%02x', r, g, b)
            end
            return target
        end
        -- Tween UI thật: chia nhỏ thời gian và cập nhật thuộc tính mỗi khung hình (ease-out mềm).
        function UIService.Tween(name, props, duration)
            local el = uiElements[name]
            if not el or type(props) ~= 'table' then return false end
            duration = math.max(0.01, duration or 0.25)
            local start = {}
            for k in pairs(props) do start[k] = el[k] end
            taskSpawn(function()
                local steps = 20
                for i = 1, steps do
                    local u = i / steps
                    local e = 1 - (1 - u) * (1 - u)
                    for k, target in pairs(props) do
                        UIService.SetProperty(name, k, uiLerpValue(start[k], target, e))
                    end
                    if i < steps then task.wait(duration / steps) end
                end
            end)
            return true
        end
        function UIService.OnClick(name, cb) uiClickCbs[name] = cb end
        function UIService.OnTextChanged(name, cb) uiChangeCbs[name] = cb end
        function UIService.RemoveCallback(name) uiClickCbs[name] = nil uiChangeCbs[name] = nil end
        function UIService.SetText(name, text) UIService.SetProperty(name, 'Text', tostring(text or '')) end
        function UIService.GetText(name) return uiElements[name] and uiElements[name].Text or '' end
        function UIService.SetImage(name, assetId) UIService.SetProperty(name, 'Image', tostring(assetId or '')) end
        function UIService.SetPlaceholder(name, text) UIService.SetProperty(name, 'PlaceholderText', tostring(text or '')) end
        function UIService.SetCanvasSize(name, w, h) UIService.SetProperty(name, 'CanvasSize', { w or 200, h or 400 }) end
        function UIService.GetCanvasSize(name) return uiElements[name] and uiElements[name].CanvasSize or { 200, 400 } end
        function UIService.SetScrollPosition(name, x, y) UIService.SetProperty(name, 'ScrollPosition', { x or 0, y or 0 }) end
        function UIService.GetScrollPosition(name) return uiElements[name] and uiElements[name].ScrollPosition or { 0, 0 } end

        -- ================= NetworkService & NetworkEventService =================
        local netServerHandlers, netClientHandlers, netInvokeHandlers = {}, {}, {}
        local netEvents = {}
        local NetworkService = {}
        function NetworkService.Create(name, parent)
            netEvents[name] = true
            return InstanceService.Create(name, 'NetworkEvent', parent or 'ReplicatedStorage')
        end
        function NetworkService.Destroy(name, index) netEvents[name] = nil return InstanceService.Destroy(name, index) end
        function NetworkService.OnServerEvent(name, cb) netEvents[name] = true netServerHandlers[name] = cb end
        function NetworkService.OnClientEvent(name, cb) netEvents[name] = true netClientHandlers[name] = cb end
        function NetworkService.FireServer(name, ...)
            local fn = netServerHandlers[name]
            if fn then taskSpawn(fn, playerName, ...) end
        end
        function NetworkService.FireClient(name, _username, ...)
            local fn = netClientHandlers[name]
            if fn then taskSpawn(fn, ...) end
        end
        function NetworkService.FireAllClients(name, ...)
            local fn = netClientHandlers[name]
            if fn then taskSpawn(fn, ...) end
        end
        function NetworkService.FireAllClientsExcept(name, exclude, ...)
            if exclude == playerName then return end
            local fn = netClientHandlers[name]
            if fn then taskSpawn(fn, ...) end
        end
        function NetworkService.InvokeServer(name, ...)
            local fn = netInvokeHandlers[name]
            if fn then return fn(playerName, ...) end
            return nil
        end
        function NetworkService.OnServerInvoke(name, cb) netInvokeHandlers[name] = cb end
        function NetworkService.Disconnect(name)
            netServerHandlers[name] = nil netClientHandlers[name] = nil netInvokeHandlers[name] = nil
        end
        function NetworkService.Exists(name) return netEvents[name] == true end
        local NetworkEventService = NetworkService

        -- ================= CollisionService =================
        local colGroups, colMatrix, instGroup = { Default = true }, {}, {}
        local CollisionService = {}
        function CollisionService.CreateGroup(g) colGroups[g] = true end
        function CollisionService.DeleteGroup(g) colGroups[g] = nil end
        function CollisionService.AssignGroup(instRef, g) instGroup[tostring(instRef)] = g end
        function CollisionService.SetCollision(a, b, enabled) colMatrix[a .. ':' .. b] = enabled colMatrix[b .. ':' .. a] = enabled end
        function CollisionService.GetGroup(instRef) return instGroup[tostring(instRef)] or 'Default' end
        function CollisionService.GetGroups() local o = {} for g in pairs(colGroups) do o[#o + 1] = g end return o end

        -- ================= LightingService =================
        local lightingState = { TimeOfDay = '12:00:00', Weather = 'Clear', WeatherIntensity = 0, FogEnabled = false }
        local LightingService = {}
        function LightingService.SetTime(t) lightingState.TimeOfDay = t send({ t = 'lighting', op = 'time', value = t }) end
        function LightingService.GetTime() return lightingState.TimeOfDay end
        function LightingService.SetWeather(w, intensity) lightingState.Weather = w lightingState.WeatherIntensity = intensity or 0 send({ t = 'lighting', op = 'weather', weather = w, intensity = intensity or 0 }) end
        function LightingService.GetWeather() return lightingState.Weather, lightingState.WeatherIntensity end
        function LightingService.SetProperty(k, v) lightingState[k] = v send({ t = 'lighting', op = 'prop', key = k, value = enc(v) }) end
        function LightingService.GetProperty(k) return lightingState[k] end
        function LightingService.SetAmbient(rgba) lightingState.Ambient = rgba send({ t = 'lighting', op = 'ambient', color = enc(toColor3(rgba)) }) end
        function LightingService.SetFog(enabled, color, startDist, endDist)
            lightingState.FogEnabled = enabled == true
            send({ t = 'lighting', op = 'fog', enabled = enabled == true, color = enc(toColor3(color)), start = startDist or 50, ['end'] = endDist or 300 })
        end

        -- ================= NotificationService =================
        local notifSeq, notifDismissCbs = 0, {}
        local NotificationService = {}
        function NotificationService.Send(username, title, msg, kind, dur)
            notifSeq += 1
            send({ t = 'notify', id = notifSeq, target = username, title = tostring(title or ''), message = tostring(msg or ''), kind = kind or 'Toast', duration = dur or 3 })
            return notifSeq
        end
        function NotificationService.SendAll(title, msg, kind, dur) return NotificationService.Send('*', title, msg, kind, dur) end
        function NotificationService.Dismiss(username, id)
            send({ t = 'notify_dismiss', id = id })
            if notifDismissCbs[username] then taskSpawn(notifDismissCbs[username], id) end
        end
        function NotificationService.OnDismiss(username, cb) notifDismissCbs[username] = cb end

        -- ================= InventoryService (WorldServicesDO SQLite) =================
        local InventoryService = {}
        function InventoryService.GetInventory(u) return callService('InventoryService', 'getInventory', { username = u }) or {} end
        function InventoryService.AddItem(u, itemId, qty, meta) return callService('InventoryService', 'addItem', { username = u, itemId = itemId, quantity = qty or 1, metadata = meta }) end
        function InventoryService.RemoveItem(u, itemId, qty) return callService('InventoryService', 'removeItem', { username = u, itemId = itemId, quantity = qty or 1 }) == true end
        function InventoryService.HasItem(u, itemId) return callService('InventoryService', 'hasItem', { username = u, itemId = itemId }) == true end
        function InventoryService.GetItemCount(u, itemId) return callService('InventoryService', 'getItemCount', { username = u, itemId = itemId }) or 0 end
        function InventoryService.ClearInventory(u) return callService('InventoryService', 'clear', { username = u }) end
        function InventoryService.TransferItem(fromU, toU, itemId, qty) return callService('InventoryService', 'transfer', { username = fromU, to = toU, itemId = itemId, quantity = qty or 1 }) == true end

        -- ================= LeaderboardService (WorldServicesDO SQLite) =================
        local LeaderboardService = {}
        function LeaderboardService.CreateBoard(name, order) return callService('LeaderboardService', 'createBoard', { board = name, order = order or 'Descending' }) end
        function LeaderboardService.DeleteBoard(name) return callService('LeaderboardService', 'deleteBoard', { board = name }) end
        function LeaderboardService.SetScore(name, u, s) return callService('LeaderboardService', 'setScore', { board = name, username = u, score = s or 0 }) end
        function LeaderboardService.GetScore(name, u) return callService('LeaderboardService', 'getScore', { board = name, username = u }) or 0 end
        function LeaderboardService.AddScore(name, u, d) return callService('LeaderboardService', 'addScore', { board = name, username = u, delta = d or 0 }) or 0 end
        function LeaderboardService.GetTopPlayers(name, limit) return callService('LeaderboardService', 'getTop', { board = name, limit = limit or 10 }) or {} end
        function LeaderboardService.GetRank(name, u) return callService('LeaderboardService', 'getRank', { board = name, username = u }) end
        function LeaderboardService.ResetBoard(name) return callService('LeaderboardService', 'reset', { board = name }) end

        -- ================= SpawnService (WorldServicesDO SQLite) =================
        local spawnAssign = {}
        local SpawnService = {}
        function SpawnService.CreateSpawn(name, pos) return callService('SpawnService', 'set', { name = name, pos = enc(toVec3(pos)) }) end
        function SpawnService.DeleteSpawn(name) return callService('SpawnService', 'delete', { name = name }) end
        function SpawnService.SetSpawn(name, pos) return callService('SpawnService', 'set', { name = name, pos = enc(toVec3(pos)) }) end
        function SpawnService.GetSpawn(name) return callService('SpawnService', 'get', { name = name }) end
        function SpawnService.GetAllSpawns() return callService('SpawnService', 'getAll', {}) or {} end
        function SpawnService.AssignSpawn(kind, u, name) spawnAssign[kind .. ':' .. u] = name return callService('SpawnService', 'assign', { targetType = kind, username = u, spawnName = name }) end
        function SpawnService.RespawnAt(_kind, u, name) local p = SpawnService.GetSpawn(name) if p then send({ t = 'teleport', target = u, pos = p }) end end
        function SpawnService.Respawn(kind, u) local name = spawnAssign[kind .. ':' .. u] if name then SpawnService.RespawnAt(kind, u, name) end end

        -- ================= CameraService =================
        local CameraService = {}
        function CameraService.SetType(u, kind) send({ t = 'camera', op = 'type', target = u, kind = kind }) end
        function CameraService.SetPosition(u, pos, lookAt) send({ t = 'camera', op = 'pos', target = u, pos = enc(toVec3(pos)), lookAt = lookAt and enc(toVec3(lookAt)) or nil }) end
        function CameraService.SetFOV(u, fov) send({ t = 'camera', op = 'fov', target = u, fov = fov or 60 }) end
        function CameraService.LockTo(u, instRef) send({ t = 'camera', op = 'lock', target = u, inst = tostring(instRef) }) end
        function CameraService.Unlock(u) send({ t = 'camera', op = 'unlock', target = u }) end
        function CameraService.Shake(u, intensity, dur) send({ t = 'camera', op = 'shake', target = u, intensity = intensity or 0.5, duration = dur or 0.3 }) end
        function CameraService.Reset(u) send({ t = 'camera', op = 'reset', target = u }) end

        -- ================= AnalyticsService (WorldServicesDO SQLite) =================
        local AnalyticsService = {}
        function AnalyticsService.TrackEvent(name, u, props) return callService('AnalyticsService', 'trackEvent', { name = name, username = u, props = props }) end
        function AnalyticsService.TrackError(msg, u, props) return callService('AnalyticsService', 'trackError', { message = msg, username = u, props = props }) end
        function AnalyticsService.SetCounter(k, v) return callService('AnalyticsService', 'setCounter', { metric = k, value = v or 0 }) end
        function AnalyticsService.IncrementCounter(k, d) return callService('AnalyticsService', 'incCounter', { metric = k, delta = d or 1 }) end
        function AnalyticsService.GetCounter(k) return callService('AnalyticsService', 'getCounter', { metric = k }) or 0 end
        function AnalyticsService.GetEvents(name, limit) return callService('AnalyticsService', 'getEvents', { name = name or '', limit = limit or 50 }) or {} end
        function AnalyticsService.ClearEvents(name) return callService('AnalyticsService', 'clearEvents', { name = name or '' }) end

        -- ================= AchievementService (WorldServicesDO SQLite) =================
        local achCbs = {}
        local AchievementService = {}
        function AchievementService.Register(id, name, desc, maxP) return callService('AchievementService', 'register', { id = id, name = name, description = desc, maxProgress = maxP or 1 }) end
        function AchievementService.Unregister(id) return callService('AchievementService', 'unregister', { id = id }) end
        function AchievementService.GetAll() return callService('AchievementService', 'getAll', {}) or {} end
        function AchievementService.GetProgress(u, id) return callService('AchievementService', 'getProgress', { username = u, id = id }) or 0 end
        function AchievementService.IsUnlocked(u, id) return callService('AchievementService', 'isUnlocked', { username = u, id = id }) == true end
        function AchievementService.Unlock(u, id)
            local r = callService('AchievementService', 'unlock', { username = u, id = id })
            if achCbs[u] then taskSpawn(achCbs[u], id) end
            return r
        end
        function AchievementService.SetProgress(u, id, p)
            local r = callService('AchievementService', 'setProgress', { username = u, id = id, progress = p or 0 })
            if r and r.unlocked and achCbs[u] then taskSpawn(achCbs[u], id) end
            return r
        end
        function AchievementService.AddProgress(u, id, d) return AchievementService.SetProgress(u, id, AchievementService.GetProgress(u, id) + (d or 1)) end
        function AchievementService.GetUnlocked(u) return callService('AchievementService', 'getUnlocked', { username = u }) or {} end
        function AchievementService.OnUnlock(u, cb) achCbs[u] = cb end

        -- ================= CurrencyService (WorldServicesDO SQLite) =================
        local curCbs = {}
        local CurrencyService = {}
        function CurrencyService.GetBalance(u, c) return callService('CurrencyService', 'getBalance', { username = u, currency = c }) or 0 end
        function CurrencyService.SetBalance(u, c, amt)
            local val = callService('CurrencyService', 'setBalance', { username = u, currency = c, amount = amt or 0 }) or 0
            if curCbs[u] then taskSpawn(curCbs[u], c, val, 'set') end
            return val
        end
        function CurrencyService.Add(u, c, amt)
            local val = callService('CurrencyService', 'add', { username = u, currency = c, amount = amt or 0 }) or 0
            if curCbs[u] then taskSpawn(curCbs[u], c, val, 'add') end
            return val
        end
        function CurrencyService.Deduct(u, c, amt)
            local okD = callService('CurrencyService', 'deduct', { username = u, currency = c, amount = amt or 0 }) == true
            if okD and curCbs[u] then taskSpawn(curCbs[u], c, -(amt or 0), 'deduct') end
            return okD
        end
        function CurrencyService.Transfer(fromU, toU, c, amt)
            return callService('CurrencyService', 'transfer', { username = fromU, to = toU, currency = c, amount = amt or 0 }) == true
        end
        function CurrencyService.GetAllBalances(u) return callService('CurrencyService', 'getAllBalances', { username = u }) or {} end
        function CurrencyService.OnTransaction(u, cb) curCbs[u] = cb end

        -- ================= PurchaseService (WorldServicesDO SQLite) =================
        local purchaseCbs = {}
        local PurchaseService = {}
        function PurchaseService.CreateOrder(u, itemId, amt, curType) return callService('PurchaseService', 'createOrder', { username = u, itemId = itemId, amount = amt or 1, currency = curType or 'Coin' }) end
        function PurchaseService.ConfirmOrder(id)
            local r = callService('PurchaseService', 'confirmOrder', { orderId = id })
            local o = callService('PurchaseService', 'getOrder', { orderId = id })
            if o and purchaseCbs[o.username] then taskSpawn(purchaseCbs[o.username], o) end
            return r
        end
        function PurchaseService.CancelOrder(id) return callService('PurchaseService', 'cancelOrder', { orderId = id }) end
        function PurchaseService.GetOrder(id) return callService('PurchaseService', 'getOrder', { orderId = id }) end
        function PurchaseService.GetOrderHistory(u, limit) return callService('PurchaseService', 'getOrderHistory', { username = u, limit = limit or 20 }) or {} end
        function PurchaseService.Refund(id) return callService('PurchaseService', 'refund', { orderId = id }) end
        function PurchaseService.OnPurchase(u, cb) purchaseCbs[u] = cb end

        -- ================= ChatService (WorldServicesDO SQLite) =================
        local chatCbs = {}
        local ChatService = {}
        function ChatService.CreateChannel(name) return callService('ChatService', 'createChannel', { name = name }) end
        function ChatService.DeleteChannel(name) return callService('ChatService', 'deleteChannel', { name = name }) end
        function ChatService.JoinChannel() return true end
        function ChatService.LeaveChannel() return true end
        function ChatService.SendMessage(u, name, msg)
            if callService('ChatService', 'isMuted', { username = u }) == true then return false end
            send({ t = 'chat', text = ('[%s] %s: %s'):format(name or 'General', u or '', tostring(msg or '')) })
            if chatCbs[name] then taskSpawn(chatCbs[name], u, msg) end
            return true
        end
        function ChatService.MutePlayer(u, dur) return callService('ChatService', 'mute', { username = u, duration = dur or 60 }) end
        function ChatService.UnmutePlayer(u) return callService('ChatService', 'unmute', { username = u }) end
        function ChatService.SetFilter(name, level) return callService('ChatService', 'setFilter', { name = name, filter = level }) end
        function ChatService.ShowBubble(u, msg, dur) send({ t = 'bubble', target = u, text = tostring(msg or ''), duration = dur or 4 }) end
        function ChatService.HideBubble(u) send({ t = 'bubble', target = u, text = '', duration = 0 }) end
        function ChatService.OnMessage(name, cb) chatCbs[name] = cb end

        -- ================= BadgeService (WorldServicesDO SQLite) =================
        local badgeCbs = {}
        local BadgeService = {}
        function BadgeService.Register(id, name, desc) return callService('BadgeService', 'register', { id = id, name = name, description = desc }) end
        function BadgeService.Unregister(id) return callService('BadgeService', 'unregister', { id = id }) end
        function BadgeService.Award(u, id)
            local res = callService('BadgeService', 'award', { username = u, id = id })
            if badgeCbs[u] then taskSpawn(badgeCbs[u], id) end
            return res
        end
        function BadgeService.Revoke(u, id) return callService('BadgeService', 'revoke', { username = u, id = id }) end
        function BadgeService.HasBadge(u, id) return callService('BadgeService', 'has', { username = u, id = id }) == true end
        function BadgeService.GetBadges(u) return callService('BadgeService', 'getUser', { username = u }) or {} end
        function BadgeService.GetAll() return callService('BadgeService', 'getAll', {}) or {} end
        function BadgeService.OnAward(u, cb) badgeCbs[u] = cb end

        -- ================= QuestService / RewardService / BanService (WorldServicesDO SQLite) =================
        local qCbs = {}
        local QuestService = {}
        function QuestService.Register(id, name, desc, steps, rewards) return callService('QuestService', 'register', { id = id, name = name, description = desc, steps = steps or {}, rewards = rewards or {} }) end
        function QuestService.Unregister(id) return callService('QuestService', 'unregister', { id = id }) end
        function QuestService.Assign(u, id) return callService('QuestService', 'assign', { username = u, id = id }) end
        function QuestService.Unassign(u, id) return callService('QuestService', 'unassign', { username = u, id = id }) end
        function QuestService.GetProgress(u, id) return callService('QuestService', 'getProgress', { username = u, id = id }) or {} end
        function QuestService.SetProgress(u, id, step, val) return callService('QuestService', 'setProgress', { username = u, id = id, step = tostring(step), value = val or 0 }) end
        function QuestService.AddProgress(u, id, step, d) local p = QuestService.GetProgress(u, id) return QuestService.SetProgress(u, id, step, (p[tostring(step)] or 0) + (d or 1)) end
        function QuestService.Complete(u, id) local r = callService('QuestService', 'complete', { username = u, id = id }) if qCbs[u] then taskSpawn(qCbs[u], id) end return r end
        function QuestService.IsCompleted(u, id) return callService('QuestService', 'isCompleted', { username = u, id = id }) == true end
        function QuestService.GetActive(u) return callService('QuestService', 'getActive', { username = u }) or {} end
        function QuestService.OnComplete(u, cb) qCbs[u] = cb end

        local rewardCbs = {}
        local RewardService = {}
        function RewardService.ClaimDaily(u) local s = callService('RewardService', 'claimDaily', { username = u }) or 0 if rewardCbs[u] then taskSpawn(rewardCbs[u], 'daily', s) end return s end
        function RewardService.GetDailyStreak(u) return callService('RewardService', 'getDailyStreak', { username = u }) or 0 end
        function RewardService.ClaimLoginReward(u, id) if rewardCbs[u] then taskSpawn(rewardCbs[u], 'login', id) end return true end
        function RewardService.RegisterCode(code, rewards, maxUses, exp) return callService('RewardService', 'registerCode', { code = code, rewards = rewards or {}, maxUses = maxUses or 999, expiresAt = exp }) end
        function RewardService.RevokeCode(code) return callService('RewardService', 'revokeCode', { code = code }) end
        function RewardService.GetCodeInfo(code) return callService('RewardService', 'getCodeInfo', { code = code }) end
        function RewardService.RedeemCode(u, code) local r = callService('RewardService', 'redeemCode', { username = u, code = code }) == true if r and rewardCbs[u] then taskSpawn(rewardCbs[u], 'code', code) end return r end
        function RewardService.OnClaim(u, cb) rewardCbs[u] = cb end

        local BanService = {}
        function BanService.Kick(u, reason) send({ t = 'warn', text = ('Kick %s: %s'):format(u, tostring(reason or '')) }) end
        function BanService.Ban(u, reason, dur) return callService('BanService', 'ban', { username = u, reason = reason or '', duration = dur or -1 }) end
        function BanService.Unban(u) return callService('BanService', 'unban', { username = u }) end
        function BanService.IsBanned(u) return callService('BanService', 'isBanned', { username = u }) == true end
        function BanService.GetBanInfo(u) return callService('BanService', 'getBanInfo', { username = u }) end
        function BanService.GetBanHistory(u) local i = BanService.GetBanInfo(u) return i and { i } or {} end
        function BanService.Warn(u, reason) return callService('BanService', 'warn', { username = u, reason = reason or '' }) end
        function BanService.GetWarnings(u) return callService('BanService', 'getWarnings', { username = u }) or {} end
        function BanService.ClearWarnings(u) return callService('BanService', 'clearWarnings', { username = u }) end

        -- ================= Matchmaking / Party / Dialogue / Teleport (WorldServicesDO SQLite) =================
        local mmCbs = {}
        local MatchmakingService = {}
        function MatchmakingService.CreateQueue(n, maxP) return callService('MatchmakingService', 'createQueue', { queue = n, maxPlayers = maxP or 8 }) end
        function MatchmakingService.DeleteQueue(n) return callService('MatchmakingService', 'deleteQueue', { queue = n }) end
        function MatchmakingService.Join(u, n) return callService('MatchmakingService', 'join', { username = u, queue = n }) end
        function MatchmakingService.Leave(u, n) return callService('MatchmakingService', 'leave', { username = u, queue = n }) end
        function MatchmakingService.GetQueue(n) return callService('MatchmakingService', 'getQueue', { queue = n }) end
        function MatchmakingService.CreateRoom(id, q) return callService('MatchmakingService', 'createRoom', { roomId = id, queue = q }) end
        function MatchmakingService.CloseRoom(id) return callService('MatchmakingService', 'closeRoom', { roomId = id }) end
        function MatchmakingService.GetRoom(id) return id end
        function MatchmakingService.GetRooms(q) return callService('MatchmakingService', 'getRooms', { queue = q or '' }) or {} end
        function MatchmakingService.OnMatch(n, cb) mmCbs[n] = cb end

        local pInvCbs = {}
        local PartyService = {}
        function PartyService.CreateParty(leader, maxS) return callService('PartyService', 'create', { leader = leader, maxSize = maxS or 4 }) end
        function PartyService.DisbandParty(id) return callService('PartyService', 'disband', { partyId = id }) end
        function PartyService.Invite(id, u) if pInvCbs[u] then taskSpawn(pInvCbs[u], id) end end
        function PartyService.AcceptInvite(id, u) return callService('PartyService', 'join', { partyId = id, username = u }) end
        function PartyService.DeclineInvite() end
        function PartyService.Kick(id, u) return callService('PartyService', 'leave', { partyId = id, username = u }) end
        function PartyService.Leave(id, u) return callService('PartyService', 'leave', { partyId = id, username = u }) end
        function PartyService.GetParty(id) return callService('PartyService', 'get', { partyId = id }) end
        function PartyService.GetPartyOf() return nil end
        function PartyService.TransferLeader() end
        function PartyService.OnInvite(u, cb) pInvCbs[u] = cb end

        local dlgCur, dlgStart, dlgEnd, dlgChoice = {}, {}, {}, {}
        local DialogueService = {}
        function DialogueService.Register(id, npc, nodes) return callService('DialogueService', 'register', { id = id, npc = npc, nodes = nodes or {} }) end
        function DialogueService.Unregister(id) return callService('DialogueService', 'unregister', { id = id }) end
        function DialogueService.Start(u, id)
            local d = callService('DialogueService', 'get', { id = id })
            if not d then return false end
            dlgCur[u] = { id = id, npc = d.npc, index = 1 }
            if dlgStart[d.npc] then taskSpawn(dlgStart[d.npc], u, id) end
            return true
        end
        function DialogueService.End(u) local c = dlgCur[u] if not c then return end dlgCur[u] = nil if dlgEnd[c.npc] then taskSpawn(dlgEnd[c.npc], u, c.id) end end
        function DialogueService.GetCurrent(u) return dlgCur[u] end
        function DialogueService.Choose(u, idx) local c = dlgCur[u] if c and dlgChoice[c.id] then taskSpawn(dlgChoice[c.id], u, idx) end end
        function DialogueService.OnStart(npc, cb) dlgStart[npc] = cb end
        function DialogueService.OnEnd(npc, cb) dlgEnd[npc] = cb end
        function DialogueService.OnChoice(id, cb) dlgChoice[id] = cb end

        local tpCbs = {}
        local TeleportService = {}
        function TeleportService.RegisterZone(name, serverId, pos) return callService('TeleportService', 'register', { name = name, serverId = serverId, pos = enc(toVec3(pos)) }) end
        function TeleportService.UnregisterZone(name) return callService('TeleportService', 'unregister', { name = name }) end
        function TeleportService.GetZone(name) return callService('TeleportService', 'get', { name = name }) end
        function TeleportService.GetZones() return callService('TeleportService', 'getAll', {}) or {} end
        function TeleportService.TeleportToZone(u, z, pos)
            local zone = not pos and TeleportService.GetZone(z) or nil
            local target = pos and enc(toVec3(pos)) or (zone and zone.pos)
            if target then send({ t = 'teleport', target = u, pos = target }) end
            if tpCbs[u] then taskSpawn(tpCbs[u], z, target) end
        end
        function TeleportService.TeleportToServer(u, _s, pos) if pos then send({ t = 'teleport', target = u, pos = enc(toVec3(pos)) }) end end
        function TeleportService.TeleportGroup(users, z, pos) for _, u in ipairs(users or {}) do TeleportService.TeleportToZone(u, z, pos) end end
        function TeleportService.OnTeleport(u, cb) tpCbs[u] = cb end

        local cooldowns, cdCbs = {}, {}
        local CooldownService = {}
        function CooldownService.Start(u, id, dur)
            cooldowns[u .. ':' .. id] = clock + (dur or 1)
            local key = u .. ':' .. id
            task.delay(dur or 1, function() if cdCbs[key] then cdCbs[key]() end end)
        end
        function CooldownService.Cancel(u, id) cooldowns[u .. ':' .. id] = nil end
        function CooldownService.GetRemaining(u, id) return math.max(0, (cooldowns[u .. ':' .. id] or 0) - clock) end
        function CooldownService.IsReady(u, id) return CooldownService.GetRemaining(u, id) <= 0 end
        function CooldownService.GetAll(u)
            local o = {} local prefix = u .. ':'
            for k, t in pairs(cooldowns) do if k:sub(1, #prefix) == prefix then o[k:sub(#prefix + 1)] = math.max(0, t - clock) end end
            return o
        end
        function CooldownService.Reset(u, id) cooldowns[u .. ':' .. id] = nil end
        function CooldownService.OnReady(u, id, cb) cdCbs[u .. ':' .. id] = cb end

        -- ================= Effect / Marketplace / Pass / Trading / Mail / Crafting =================
        local EffectService = {}
        function EffectService.Emit(id, pos, props) send({ t = 'effect', op = 'emit', id = id, pos = enc(toVec3(pos)), props = props or {} }) end
        function EffectService.EmitOn(id, instRef, props) local i = resolveInst(instRef) EffectService.Emit(id, i and rawget(i, '__props').Position or Vector3new(0, 0, 0), props) end
        function EffectService.Stop(id) send({ t = 'effect', op = 'stop', id = id }) end
        function EffectService.StopAll() send({ t = 'effect', op = 'stopAll' }) end
        function EffectService.ScreenEffect(u, kind, props, dur) send({ t = 'screen_effect', target = u, kind = kind, props = props or {}, duration = dur or 1 }) end
        function EffectService.ClearScreenEffect(u) send({ t = 'screen_effect', target = u, kind = '', duration = 0 }) end

        local mkSaleCbs, mkBuyCbs = {}, {}
        local MarketplaceService = {}
        function MarketplaceService.ListItem(seller, itemId, price, cur, qty) return callService('MarketplaceService', 'listItem', { seller = seller, itemId = itemId, price = price or 0, currency = cur or 'Coin', quantity = qty or 1 }) end
        function MarketplaceService.DelistItem(id) return callService('MarketplaceService', 'delist', { listingId = id }) end
        function MarketplaceService.GetListing(id) return callService('MarketplaceService', 'getListing', { listingId = id }) end
        function MarketplaceService.GetListings(seller) return callService('MarketplaceService', 'getListings', { seller = seller }) or {} end
        function MarketplaceService.Search(query) return callService('MarketplaceService', 'search', { query = query or '' }) or {} end
        function MarketplaceService.Buy(u, id, qty)
            local l = MarketplaceService.GetListing(id)
            local okB = callService('MarketplaceService', 'buy', { username = u, listingId = id, quantity = qty or 1 }) == true
            if okB and l then
                if mkSaleCbs[l.seller] then taskSpawn(mkSaleCbs[l.seller], l, u, qty or 1) end
                if mkBuyCbs[u] then taskSpawn(mkBuyCbs[u], l, qty or 1) end
            end
            return okB
        end
        function MarketplaceService.GetTransactionHistory() return {} end
        function MarketplaceService.OnSale(seller, cb) mkSaleCbs[seller] = cb end
        function MarketplaceService.OnPurchase(u, cb) mkBuyCbs[u] = cb end

        local passCbs = {}
        local PassService = {}
        function PassService.Register(id, name, desc, perms) return callService('PassService', 'register', { passId = id, name = name, description = desc, permissions = perms or {} }) end
        function PassService.Unregister(id) return callService('PassService', 'unregister', { passId = id }) end
        function PassService.Grant(u, id) local r = callService('PassService', 'grant', { username = u, passId = id }) if passCbs[u] then taskSpawn(passCbs[u], id) end return r end
        function PassService.Revoke(u, id) return callService('PassService', 'revoke', { username = u, passId = id }) end
        function PassService.HasPass(u, id) return callService('PassService', 'hasPass', { username = u, passId = id }) == true end
        function PassService.GetPasses(u) return callService('PassService', 'getPasses', { username = u }) or {} end
        function PassService.GetAll() return callService('PassService', 'getAll', {}) or {} end
        function PassService.CheckPermission(u, perm) return callService('PassService', 'checkPermission', { username = u, permission = perm }) == true end
        function PassService.OnGrant(u, cb) passCbs[u] = cb end

        local trCbs = {}
        local TradingService = {}
        function TradingService.CreateTrade(a, b) return callService('TradingService', 'create', { from = a, to = b }) end
        function TradingService.CancelTrade(id) return callService('TradingService', 'cancel', { tradeId = id }) end
        function TradingService.SetOffer(id, u, offer) return callService('TradingService', 'setOffer', { tradeId = id, username = u, offer = offer or {} }) end
        function TradingService.GetOffer(id, u) local t = TradingService.GetTrade(id) return t and t.offers and t.offers[u] or nil end
        function TradingService.Confirm(id, u)
            local r = callService('TradingService', 'confirm', { tradeId = id, username = u })
            local t = TradingService.GetTrade(id)
            if t and t.status == 'completed' then
                if trCbs[t.from_user] then taskSpawn(trCbs[t.from_user], t) end
                if trCbs[t.to_user] then taskSpawn(trCbs[t.to_user], t) end
            end
            return r
        end
        function TradingService.Decline(id) return callService('TradingService', 'decline', { tradeId = id }) end
        function TradingService.GetTrade(id) return callService('TradingService', 'getTrade', { tradeId = id }) end
        function TradingService.GetTradeHistory() return {} end
        function TradingService.OnTradeComplete(u, cb) trCbs[u] = cb end

        local mailCbs = {}
        local MailService = {}
        function MailService.Send(fromU, toU, subj, body, att)
            local id = callService('MailService', 'send', { from = fromU, to = toU, subject = subj, body = body, attachments = att })
            if mailCbs[toU] then taskSpawn(mailCbs[toU], { id = id, from = fromU, to = toU, subject = subj, body = body }) end
            return id
        end
        function MailService.GetInbox(u, limit) return callService('MailService', 'inbox', { username = u, limit = limit or 20 }) or {} end
        function MailService.GetOutbox(u, limit) return callService('MailService', 'outbox', { username = u, limit = limit or 20 }) or {} end
        function MailService.GetMail(id) return callService('MailService', 'get', { mailId = id }) end
        function MailService.Read(id) return callService('MailService', 'read', { mailId = id }) end
        function MailService.Delete(id) return callService('MailService', 'delete', { mailId = id }) end
        function MailService.ClaimAttachments(id, u) return callService('MailService', 'claim', { mailId = id, username = u }) end
        function MailService.OnReceive(u, cb) mailCbs[u] = cb end

        local craftCbs = {}
        local CraftingService = {}
        function CraftingService.RegisterRecipe(id, name, ing, out) return callService('CraftingService', 'register', { recipeId = id, name = name, ingredients = ing or {}, output = out or {} }) end
        function CraftingService.UnregisterRecipe(id) return callService('CraftingService', 'unregister', { recipeId = id }) end
        function CraftingService.GetRecipe(id) return callService('CraftingService', 'get', { recipeId = id }) end
        function CraftingService.GetAllRecipes() return callService('CraftingService', 'getAll', {}) or {} end
        function CraftingService.CanCraft(u, id)
            local r = CraftingService.GetRecipe(id) if not r then return false end
            for _, ing in ipairs(r.ingredients or {}) do
                if InventoryService.GetItemCount(u, ing.ItemId) < (ing.Quantity or 1) then return false end
            end
            return true
        end
        function CraftingService.Craft(u, id, qty)
            local okC = callService('CraftingService', 'craft', { username = u, recipeId = id, quantity = qty or 1 }) == true
            if okC and craftCbs[u] then taskSpawn(craftCbs[u], id, qty or 1) end
            return okC
        end
        function CraftingService.GetCraftHistory() return {} end
        function CraftingService.OnCraft(u, cb) craftCbs[u] = cb end

        -- ================= InputService / UserInputService =================
        local keyDownCbs, keyUpCbs, keysDown, mouseClickCbs, mouseMoveCbs, actionCbs = {}, {}, {}, {}, {}, {}
        local mousePos, mouseButtons = { 0, 0 }, {}
        local InputService = {}
        InputService.InputBegan = Signal()
        InputService.InputEnded = Signal()
        InputService.InputChanged = Signal()
        function InputService.OnKeyPress(u, key, cb) keyDownCbs[tostring(key):upper()] = cb end
        function InputService.OnKeyRelease(u, key, cb) keyUpCbs[tostring(key):upper()] = cb end
        function InputService.OnMouseClick(u, btn, cb) mouseClickCbs[btn or 'Left'] = cb end
        function InputService.OnMouseMove(u, cb) mouseMoveCbs[u] = cb end
        function InputService.OnTouch() end
        function InputService.BindAction(name, keys, cb) actionCbs[name] = { keys = keys or {}, cb = cb } end
        function InputService.UnbindAction(name) actionCbs[name] = nil end
        function InputService.IsKeyDown(_u, key) return keysDown[tostring(key):upper()] == true end
        function InputService.IsGamepadButtonDown() return false end
        function InputService.MouseBehavior(_u, mode) send({ t = 'camera', op = 'behavior', kind = tostring(mode or '') }) end
        function InputService.Remove(_u, key) local k = tostring(key):upper() keyDownCbs[k] = nil keyUpCbs[k] = nil end
        function InputService.GetMouseLocation() return mousePos end
        function InputService.GetMouseButtonsPressed() return mouseButtons end

        -- ================= SoundService =================
        local SoundService = { Volume = 1, AmbientReverb = 'NoReverb' }
        function SoundService.SetVolume(v) SoundService.Volume = math.max(0, math.min(1, v or 1)) end
        function SoundService.GetVolume() return SoundService.Volume end
        function SoundService.SetAmbientReverb(kind) SoundService.AmbientReverb = tostring(kind or 'NoReverb') end
        function SoundService.GetAmbientReverb() return SoundService.AmbientReverb end
        function SoundService.PlayLocalSound(_u, id, vol)
            send({ t = 'sfx', op = 'play', id = tostring(id or ''), pos = { 0, 0, 0 }, volume = vol or 1, rolloff = 50 })
        end
        function SoundService.PlayLoopedSound(_u, id, vol) send({ t = 'audio', op = 'new', name = 'SoundServiceLoop', id = tostring(id or '') }) AudioService.SetVolume('SoundServiceLoop', vol or 1) AudioService.Loop('SoundServiceLoop', true) end
        function SoundService.StopAll() send({ t = 'audio', op = 'stop', name = 'SoundServiceLoop' }) end

        -- ================= Debris =================
        local Debris = {}
        function Debris:AddItem(item, delay)
            local inst = resolveInst(item)
            if not inst then return end
            task.delay(math.max(0, delay or 1), function()
                if rawget(inst, '__parent') ~= nil or guidMap[ensureGuid(inst)] then
                    unregisterNamed(inst)
                    inst:Destroy()
                end
            end)
        end
        function Debris:SetMaxItems() end
        function Debris:GetMaxItems() return 1000 end

        -- ================= ContextActionService =================
        local ContextActionService = {}
        function ContextActionService.BindAction(name, fn, _touch, ...)
            local keys = { ... }
            actionCbs[name] = { keys = keys, cb = fn }
        end
        function ContextActionService.BindActionAtPriority(name, fn, _touch, _pri, ...)
            local keys = { ... }
            actionCbs[name] = { keys = keys, cb = fn }
        end
        function ContextActionService.UnbindAction(name) actionCbs[name] = nil end
        function ContextActionService.UnbindAllActions() for k in pairs(actionCbs) do actionCbs[k] = nil end end
        function ContextActionService.GetBoundActions()
            local o = {} for k in pairs(actionCbs) do o[#o + 1] = k end return o
        end
        function ContextActionService.SetTitle(_name, _title) end
        function ContextActionService.SetPosition(_name, _pos) end

        -- ================= StarterGui =================
        local coreGui = {}
        local StarterGui = {}
        function StarterGui.SetCore(name, value) coreGui[tostring(name)] = value return true end
        function StarterGui.GetCore(name) return coreGui[tostring(name)] end
        function StarterGui.SetCoreGuiEnabled(kind, enabled) coreGui['CoreGui:' .. tostring(kind)] = enabled == true return true end
        function StarterGui.GetCoreGuiEnabled(kind) return coreGui['CoreGui:' .. tostring(kind)] ~= false end
        function StarterGui.SetPlayerHealthBarVisible(v) coreGui.HealthBar = v == true end
        function StarterGui.SetPlayerListVisible(v) coreGui.PlayerList = v == true end
        function StarterGui.CanSetCore() return true end

        -- ================= CollectionService =================
        local tags = {}
        local CollectionService = {}
        function CollectionService.AddTag(instRef, tag)
            local inst = resolveInst(instRef)
            if not inst then return false end
            local g = ensureGuid(inst)
            tags[tag] = tags[tag] or {}
            if not tags[tag][g] then tags[tag][g] = inst end
            return true
        end
        function CollectionService.RemoveTag(instRef, tag)
            local inst = resolveInst(instRef)
            if inst and tags[tag] then tags[tag][ensureGuid(inst)] = nil end
            return true
        end
        function CollectionService.HasTag(instRef, tag)
            local inst = resolveInst(instRef)
            return inst ~= nil and tags[tag] ~= nil and tags[tag][ensureGuid(inst)] ~= nil
        end
        function CollectionService.GetTagged(tag)
            local o = {} if tags[tag] then for _, inst in pairs(tags[tag]) do o[#o + 1] = inst end end return o
        end
        function CollectionService.GetTags(instRef)
            local inst = resolveInst(instRef)
            if not inst then return {} end
            local g = ensureGuid(inst)
            local o = {} for tag, set in pairs(tags) do if set[g] then o[#o + 1] = tag end end return o
        end
        function CollectionService.GetInstanceAddedSignal(_tag) return Signal() end
        function CollectionService.GetInstanceRemovedSignal(_tag) return Signal() end

        local PathfindingService = {}
        function PathfindingService.ComputePath(_npc, dest) return { toVec3(dest) } end
        function PathfindingService.MoveTo(npc, dest) send({ t = 'print', text = ('Pathfinding MoveTo %s -> %s'):format(npc, tostring(dest)) }) end
        function PathfindingService.MoveAlongWaypoints() end
        function PathfindingService.Stop() end
        function PathfindingService.Pause() end
        function PathfindingService.Resume() end
        function PathfindingService.GetWaypoints() return {} end
        function PathfindingService.OnReached() end
        function PathfindingService.OnBlocked() end

        local prompts, prTrig, prEnter, prExit = {}, {}, {}, {}
        local ProximityService = {}
        function ProximityService.Create(id, instRef, label, keyCode, maxDist, hold)
            local inst = resolveInst(instRef)
            local pos = inst and rawget(inst, '__props').Position or Vector3new(0, 0, 0)
            prompts[id] = { id = id, inst = inst, label = label or 'Tương tác', key = keyCode or 'E', maxDist = maxDist or 10, hold = hold or 0, visible = true, enabled = true, inside = false }
            send({ t = 'prompt', op = 'create', id = id, guid = inst and ensureGuid(inst) or nil, pos = enc(pos), label = label or 'Tương tác', key = keyCode or 'E', maxDist = maxDist or 10 })
            return prompts[id]
        end
        function ProximityService.Remove(id) prompts[id] = nil send({ t = 'prompt', op = 'remove', id = id }) end
        function ProximityService.SetVisible(id, v)
            if prompts[id] then prompts[id].visible = v == true end
            send({ t = 'prompt', op = 'visible', id = id, visible = v == true })
        end
        function ProximityService.SetEnabled(id, v)
            if prompts[id] then prompts[id].enabled = v == true end
            send({ t = 'prompt', op = 'visible', id = id, visible = v == true })
        end
        function ProximityService.GetPrompt(id) return prompts[id] end
        function ProximityService.GetAllPrompts() return shallowCopy(prompts) end
        function ProximityService.OnTriggered(id, cb) prTrig[id] = cb end
        function ProximityService.OnEnter(id, cb) prEnter[id] = cb end
        function ProximityService.OnExit(id, cb) prExit[id] = cb end

        local userLocale = {}
        local LocalizationService = {}
        function LocalizationService.Register(key, map) return callService('LocalizationService', 'register', { key = key, translations = map or {} }) end
        function LocalizationService.Unregister(key) return callService('LocalizationService', 'unregister', { key = key }) end
        function LocalizationService.Translate(key, locale) return callService('LocalizationService', 'translate', { key = key, locale = locale or 'vi' }) or key end
        function LocalizationService.TranslateFor(key, u) return LocalizationService.Translate(key, LocalizationService.GetLocale(u)) end
        function LocalizationService.GetLocale(u) local l = callService('LocalizationService', 'getLocale', { username = u }) userLocale[u] = l return l or 'vi' end
        function LocalizationService.SetLocale(u, l) userLocale[u] = l return callService('LocalizationService', 'setLocale', { username = u, locale = l }) end
        function LocalizationService.GetSupportedLocales() return { 'vi', 'en', 'ja' } end
        function LocalizationService.ImportTable(tbl) for k, v in pairs(tbl or {}) do LocalizationService.Register(k, v) end end

        local gravity = 55
        local physProps = {}
        local PhysicsService = {}
        function PhysicsService.SetGravity(g) gravity = g or 55 send({ t = 'physics', op = 'gravity', value = gravity }) end
        function PhysicsService.GetGravity() return gravity end
        function PhysicsService.ApplyForce(instRef, force, dur) send({ t = 'physics', op = 'force', inst = tostring(instRef), force = enc(toVec3(force)), duration = dur or 0.1 }) end
        function PhysicsService.ApplyImpulse(instRef, force) send({ t = 'physics', op = 'impulse', inst = tostring(instRef), force = enc(toVec3(force)) }) end
        function PhysicsService.SetVelocity(instRef, vel)
            physProps[tostring(instRef)] = physProps[tostring(instRef)] or {}
            physProps[tostring(instRef)].vel = toVec3(vel)
            send({ t = 'physics', op = 'velocity', value = enc(toVec3(vel)) })
        end
        function PhysicsService.GetVelocity(instRef) local p = physProps[tostring(instRef)] return p and p.vel or Vector3new(0, 0, 0) end
        function PhysicsService.SetAnchored(instRef, b) local i = resolveInst(instRef) if i then i.Anchored = b == true end end
        function PhysicsService.SetMass(instRef, m) physProps[tostring(instRef)] = physProps[tostring(instRef)] or {} physProps[tostring(instRef)].mass = m end
        function PhysicsService.SetFriction(instRef, f) physProps[tostring(instRef)] = physProps[tostring(instRef)] or {} physProps[tostring(instRef)].friction = f end
        function PhysicsService.SetElasticity(instRef, e) physProps[tostring(instRef)] = physProps[tostring(instRef)] or {} physProps[tostring(instRef)].elasticity = e end

        local TextService = {}
        function TextService.MeasureText(text, _font, fontSize)
            local s = tostring(text or '')
            local fs = fontSize or 14
            return { Width = #s * fs * 0.55, Height = fs * 1.25 }
        end
        function TextService.FitText(text, maxW, _font, fontSize)
            local s = tostring(text or '')
            local fs = fontSize or 14
            local maxChars = math.max(1, math.floor((maxW or 100) / (fs * 0.55)))
            return #s <= maxChars and s or s:sub(1, maxChars)
        end
        function TextService.WrapText(text, maxW, _font, fontSize)
            local s = tostring(text or '')
            local fs = fontSize or 14
            local maxChars = math.max(1, math.floor((maxW or 100) / (fs * 0.55)))
            local lines, cur = {}, ''
            for word in s:gmatch('%S+') do
                if #cur + #word + 1 > maxChars and #cur > 0 then lines[#lines + 1] = cur cur = word
                else cur = #cur == 0 and word or (cur .. ' ' .. word) end
            end
            if #cur > 0 then lines[#lines + 1] = cur end
            return lines
        end
        function TextService.Truncate(text, maxLines, ellipsis)
            local lines = TextService.WrapText(text, 240, 'Gotham', 14)
            maxLines = maxLines or 1
            if #lines <= maxLines then return table.concat(lines, '\n') end
            lines[maxLines] = lines[maxLines] .. (ellipsis or '...')
            local out = {} for i = 1, maxLines do out[i] = lines[i] end return table.concat(out, '\n')
        end
        function TextService.Filter(_u, text) return tostring(text or '') end
        function TextService.EscapeRichText(text) return (tostring(text or ''):gsub('&', '&amp;'):gsub('<', '&lt;'):gsub('>', '&gt;')) end
        function TextService.CountCharacters(text) return #tostring(text or '') end

        -- Đăng ký toàn bộ Service vào apiGlobals & game:GetService(...)
        local allServices = {
            AccessoryService = AccessoryService,
            AudioService = AudioService,
            AudioCService = AudioService,
            SoundEffectService = SoundEffectService,
            DataStoreService = DataStoreService,
            TweenService = TweenService,
            PlayerService = PlayerService,
            HttpService = HttpService,
            UIService = UIService,
            InstanceService = InstanceService,
            NetworkService = NetworkService,
            NetworkEventService = NetworkEventService,
            CollisionService = CollisionService,
            LightingService = LightingService,
            NotificationService = NotificationService,
            InventoryService = InventoryService,
            LeaderboardService = LeaderboardService,
            SpawnService = SpawnService,
            CameraService = CameraService,
            AnalyticsService = AnalyticsService,
            AchievementService = AchievementService,
            PurchaseService = PurchaseService,
            ChatService = ChatService,
            BadgeService = BadgeService,
            CurrencyService = CurrencyService,
            QuestService = QuestService,
            RewardService = RewardService,
            BanService = BanService,
            MatchmakingService = MatchmakingService,
            PartyService = PartyService,
            DialogueService = DialogueService,
            TeleportService = TeleportService,
            CooldownService = CooldownService,
            EffectService = EffectService,
            MarketplaceService = MarketplaceService,
            PassService = PassService,
            TradingService = TradingService,
            MailService = MailService,
            CraftingService = CraftingService,
            InputService = InputService,
            UserInputService = InputService,
            TweenInfo = TweenInfo,
            SoundService = SoundService,
            Debris = Debris,
            ContextActionService = ContextActionService,
            StarterGui = StarterGui,
            CollectionService = CollectionService,
            PathfindingService = PathfindingService,
            ProximityService = ProximityService,
            LocalizationService = LocalizationService,
            PhysicsService = PhysicsService,
            TextService = TextService,
        }
        for k, v in pairs(allServices) do
            apiGlobals[k] = v
            services[k] = v
        end
        apiGlobals.require = function(target)
            if type(target) == 'table' then
                local g = ensureGuid(target)
                return loadModule(g, rawget(target, '__props').Source)
            end
            return InstanceService.require(target)
        end
        """;
}
