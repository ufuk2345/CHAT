using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows;
using Microsoft.Win32;

namespace AtolyeChat;

public partial class MainWindow
{
    private readonly HashSet<string> globallyMutedUserIds = new();
    private readonly HashSet<string> globallyKickedUserIds = new();
    private readonly Dictionary<string, (string Path, string RoomId, long Size, string? TargetPeerId, HashSet<string> Recipients, string? BatchId, int BatchIndex, long ModifiedUtc)> pendingFileOffers = new();
    private readonly object pendingFileOffersLock = new();
    private readonly Dictionary<(string Session, string Message), List<MessageReaction>> earlyReactions = new();
    private string? localReactionKey;

    private bool IsUserGloballyMuted(string userId) =>
        !string.IsNullOrWhiteSpace(userId) && globallyMutedUserIds.Contains(userId);

    private bool IsUserGloballyKicked(string userId) =>
        !string.IsNullOrWhiteSpace(userId) && globallyKickedUserIds.Contains(userId);

    private bool AmIGloballyMuted => IsUserGloballyMuted(myId) && !IsPrivileged;
    private bool AmIGloballyKicked => IsUserGloballyKicked(myId) && !IsPrivileged;

    // =====================================================================
    //  AĞ BAŞLATMA / DURDURMA
    // =====================================================================

    // Aynı bilgisayarda UDP yayını tüm dinleyicilere ulaşmayabilir.
    // Ayrı yerel soket yalnızca çalışan CHAT örneklerine keşif bildirimi yollar.
    private const int LastChatPort = ChatPort + 31;
    private int listenPort;
    private UdpClient? localDiscovery;
    private EventWaitHandle? localPresence;
    private static string PresenceKey(int port) => $@"Local\AtolyeChat.Local.{port}";

    private void BindChatListener()
    {
        for (int port = ChatPort; port <= LastChatPort; port++)
        {
            var listener = new TcpListener(IPAddress.Any, port) { ExclusiveAddressUse = true };
            try
            {
                listener.Start();
                var local = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
                tcp = listener;
                localDiscovery = local;
                listenPort = port;
                localPresence = new EventWaitHandle(false, EventResetMode.ManualReset, PresenceKey(port));
                return;
            }
            catch (SocketException ex) when (port < LastChatPort &&
                ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
            {
                listener.Stop();
            }
            catch { listener.Stop(); throw; }
        }
    }

    private void CloseDiscovery()
    {
        localPresence?.Dispose();
        localPresence = null;
        localDiscovery?.Dispose();
        localDiscovery = null;
        udp?.Dispose();
        udp = null;
    }

    private async Task StartNetwork()
    {
        try
        {
            cancellation = new CancellationTokenSource();

            udp = new UdpClient();
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            udp.EnableBroadcast = true;

            BindChatListener();

            _ = ListenForUsers(udp, cancellation.Token);
            _ = ListenForUsers(localDiscovery!, cancellation.Token);
            _ = ListenForTcp(cancellation.Token);
            _ = AnnounceLoop(cancellation.Token);
            _ = CleanupStalePeersLoop(cancellation.Token);
            networkReady = true;
            RefreshUsers();
            RefreshProfileCard();
        }
        catch (Exception ex)
        {
            cancellation?.Cancel();
            CloseDiscovery();
            tcp?.Stop();
            networkReady = false;
            RefreshUsers();
            RefreshProfileCard();
            AddSystemMessage(generalSession, "Yerel ağ bağlantısı kurulamadı. Mesajlar gönderilemez.");
            MessageBox.Show("Ağ başlatılamadı: " + ex.Message, "CHAT");
        }

        await Task.CompletedTask;
    }

    private void StopNetwork()
    {
        try
        {
            StopAssistance();
            pendingShareDialog?.Close();
            foreach (var link in privateStreams.Values.ToArray()) EndPrivateStream(link.Session, false);
            foreach (var window in fullScreenViews.Values.ToArray()) window.Close();
            foreach (var viewer in screenViews.Values.ToArray()) viewer.Cancel();
            foreach (var roomId in myScreenShareTimers.Keys.ToList())
                StopScreenShareCapture(roomId);

            // Normal çıkışta odalar önceden kapatılır. Sistem kapanırken UI iş parçacığını bekletme.
            if (!_ownedRoomsNotifiedOnClose)
            {
                _ownedRoomsNotifiedOnClose = true;
                _ = CloseOwnedRoomsOnExitAsync();
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        finally
        {
            networkReady = false;
            cancellation?.Cancel();
            CloseDiscovery();
            tcp?.Stop();
            tcp = null;
        }
    }

    private async Task<bool> SendTcpPacketAsync(PeerInfo? recipient, NetworkPacket? pkt, int timeoutSeconds = 4,
        CancellationToken cancellationToken = default)
    {
        if (recipient == null || pkt == null)
            return false;

        try
        {
            using TcpClient client = new();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            await client.ConnectAsync(recipient.Address, recipient.ListenPort, cts.Token);
            using NetworkStream stream = client.GetStream();
            byte[] data = Encoding.UTF8.GetBytes(JsonUtil.Serialize(pkt.ForPeer(recipient.Id)) + "\n");
            await stream.WriteAsync(data, cts.Token);
            if (((pkt.Type == "message" || pkt.Type == "edit_message") && pkt.SupportsReceipts) || (pkt.Type == "file_offer" && pkt.FileReceipts))
            {
                var receipt = new byte[1];
                await stream.ReadExactlyAsync(receipt, cts.Token);
                return receipt[0] == 1;
            }
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SendTcp] HATA: {ex.Message}");
            return false;
        }
    }

    private async Task BroadcastGlobalMuteAsync(string targetUserId, string targetDisplayName, bool muted)
    {
        if (string.IsNullOrWhiteSpace(targetUserId) || targetUserId == myId)
            return;

        string cleanName = (targetDisplayName ?? "")
            .Replace(" [Yönetici]", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" [Yetkili]", "", StringComparison.OrdinalIgnoreCase)
            .Trim();

        if (muted)
            globallyMutedUserIds.Add(targetUserId);
        else
            globallyMutedUserIds.Remove(targetUserId);

        RefreshUsers();
        RefreshAllRoomMemberLists();

        AddSystemMessage(generalSession, muted
            ? $"{cleanName} genel olarak susturuldu."
            : $"{cleanName} kullanıcısının genel susturması kaldırıldı.");

        var packet = new NetworkPacket
        {
            Type = "room_mute",
            Id = myId,
            Name = username,
            IsAdmin = isAdminAuthenticated,
            AdminColorHex = MySpecialColorHex,
            TargetId = targetUserId,
            RoomId = "",
            IsMuted = muted,
            Text = cleanName
        };

        foreach (var peer in peers.Values.ToList())
            await SendTcpPacketAsync(peer, packet);

        if (udp != null)
        {
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(JsonUtil.Serialize(packet));
                await udp.SendAsync(data, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
            }
            catch
            {
            }
        }
    }

    private async Task BroadcastGlobalKickAsync(string targetUserId, string targetDisplayName, bool isCurrentlyKicked)
    {
        if (string.IsNullOrWhiteSpace(targetUserId) || targetUserId == myId)
            return;

        string cleanName = (targetDisplayName ?? "")
            .Replace(" [Yönetici]", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" [Yetkili]", "", StringComparison.OrdinalIgnoreCase)
            .Trim();

        bool unkick = isCurrentlyKicked;
        if (unkick)
            globallyKickedUserIds.Remove(targetUserId);
        else
            globallyKickedUserIds.Add(targetUserId);

        RefreshUsers();
        RefreshAllRoomMemberLists();

        AddSystemMessage(generalSession, unkick
            ? $"{cleanName} için sunucu kick işlemi kaldırıldı."
            : $"{cleanName} sunucudan kicklendi.");

        var packet = new NetworkPacket
        {
            Type = "room_kick",
            Id = myId,
            Name = username,
            IsAdmin = isAdminAuthenticated,
            AdminColorHex = MySpecialColorHex,
            TargetId = targetUserId,
            RoomId = "",
            IsMuted = unkick,
            Text = cleanName
        };

        foreach (var peer in peers.Values.ToList())
            await SendTcpPacketAsync(peer, packet);

        if (udp != null)
        {
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(JsonUtil.Serialize(packet));
                await udp.SendAsync(data, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
            }
            catch
            {
            }
        }
    }

    private async Task AnnouncePresenceAsync()
    {
        if (udp == null || isExiting)
            return;

        try
        {
            var settings = AppSettings.Current;
            bool preset = AvatarPresets.Any(a => a.Id == customAvatarPath);
            if (!preset && settings.ShareAvatar) ReadAvatar();
            var announcement = new NetworkPacket
            {
                Type = "hello", ListenPort = listenPort,
                    SupportsReceipts = true, FileReceipts = true,
                ProfileFrame = (preset ? settings.SharePresetAvatar : string.IsNullOrEmpty(customAvatarPath) || settings.ShareAvatar)
                    ? CurrentAvatarFrame() : 0,
                ProfileThumb = !preset && settings.ShareAvatar ? avatarThumbnail : null,
                ProfileSymbol = preset ? (settings.SharePresetAvatar ? customAvatarPath : null)
                    : settings.ShareAvatar ? myAvatarEmoji : null,
                ProfileColor = !preset && settings.ShareAvatar ? myAvatarColorHex : null,
                    ActiveRooms = joinedRoomIds.Where(id => id != GeneralRoomId && knownRooms.ContainsKey(id)).ToArray(),
                    LiveRooms = myScreenShareTimers.Keys.Where(id => !privateStreams.ContainsKey(id)).ToArray(),
                Id = myId,
                Name = username,
                IsAdmin = isAdminAuthenticated,
                AdminColorHex = MySpecialColorHex,
                Rooms = knownRooms.Values.Where(r => r.OwnerId == myId).ToList()
            };

            byte[] data = Encoding.UTF8.GetBytes(JsonUtil.Serialize(announcement));
            if (localDiscovery is { } local)
            {
                for (int port = ChatPort; port <= LastChatPort; port++)
                {
                    if (port == listenPort || !EventWaitHandle.TryOpenExisting(PresenceKey(port), out var marker)) continue;
                    using (marker)
                    {
                        try { await local.SendAsync(data, new IPEndPoint(IPAddress.Loopback, port)); }
                        catch (SocketException) { }
                    }
                }
            }
            if (udp != null) await udp.SendAsync(data, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    private async Task BroadcastRoomsAsync()
    {
        if (udp == null)
            return;

        var myRooms = knownRooms.Values.Where(r => r.OwnerId == myId).ToList();
        if (myRooms.Count == 0)
            return;

        try
        {
            var packet = new NetworkPacket
            {
                Type = "rooms",
                Id = myId,
                Name = username,
                IsAdmin = isAdminAuthenticated,
                AdminColorHex = MySpecialColorHex,
                Rooms = myRooms
            };

            byte[] data = Encoding.UTF8.GetBytes(JsonUtil.Serialize(packet));
            await udp.SendAsync(data, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
        }
        catch
        {
        }
    }

    private async Task AnnounceLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await AnnouncePresenceAsync();

                await Task.Delay(3000, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(1000, token); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task CleanupStalePeersLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(3000, token);

                Dispatcher.Invoke(() =>
                {
                    var now = DateTime.Now;

                    if (myGrantedPerms != AdminPerms.None && DateTime.UtcNow > myGrantExpiresUtc)
                    {
                        myGrantedPerms = AdminPerms.None;
                        myGrantedColorHex = "";
                        RefreshProfileCard();
                        RefreshUsers();
                        RefreshAllRoomMemberLists();
                        AddSystemMessage(generalSession, "Yetki süren doldu.");
                    }
                    var stalePeerIds = peers
                        .Where(kvp => now - kvp.Value.LastSeen > TimeSpan.FromSeconds(12))
                        .Select(kvp => kvp.Key)
                        .ToList();

                    if (stalePeerIds.Count > 0)
                    {
                        foreach (var id in stalePeerIds)
                        {
                            peers.Remove(id);
                            ForgetPublicFileRecipient(id);

                            var ownedRoomIds = knownRooms.Values
                                .Where(r => r.RoomId != GeneralRoomId &&
                                            string.Equals(r.OwnerId, id, StringComparison.OrdinalIgnoreCase))
                                .Select(r => r.RoomId)
                                .ToList();

                            foreach (var rId in ownedRoomIds)
                            {
                                if (knownRooms.TryGetValue(rId, out var rInfo))
                                    HandleRemoteRoomClosed(rId, rInfo.Name, "Sahibi");
                            }

                            foreach (var members in roomMemberIds.Values)
                                members.Remove(id);
                            if (sessions.TryGetValue($"dm_{id}", out var direct)) EndPrivateStream(direct, false);
                            lastShareInvite.Remove(id);
                            lastHelpRequest.Remove(id);
                            foreach (var sharers in roomScreenSharers.Values)
                                sharers.Remove(id);
                            foreach (var s in sessions.Values)
                            {
                                if (string.Equals(s.WatchingPeerId, id, StringComparison.OrdinalIgnoreCase))
                                    CloseScreenShareViewer(s);
                            }
                        }
                        RefreshUsers();
                        RefreshRoomsList();
                        RefreshAllRoomMemberLists();
                    }
                });
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
            }
        }
    }

    private void MergeAnnouncedRooms(List<RoomInfo>? announced, string ownerId)
    {
        if (announced == null || announced.Count == 0)
            return;

        foreach (var room in announced)
        {
            if (room == null || string.IsNullOrWhiteSpace(room.RoomId) || room.RoomId == GeneralRoomId || string.IsNullOrWhiteSpace(room.Name))
                continue;

            knownRooms[room.RoomId] = new RoomInfo
            {
                RoomId = room.RoomId,
                Name = room.Name,
                IsLocked = room.IsLocked,
                PasswordHash = room.PasswordHash ?? "",
                OwnerId = string.IsNullOrWhiteSpace(room.OwnerId) ? ownerId : room.OwnerId,
                OwnerName = room.OwnerName ?? "",
                LastSeen = DateTime.Now,
                KickedUserIds = new HashSet<string>(room.KickedUserIds ?? []),
                MutedUserIds = new HashSet<string>(room.MutedUserIds ?? [])
            };
        }
    }

    // =====================================================================
    //  UDP DİNLEYİCİ
    // =====================================================================

    private async Task ListenForUsers(UdpClient socket, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                var result = await socket.ReceiveAsync(token);
                if (socket == localDiscovery && !IPAddress.IsLoopback(result.RemoteEndPoint.Address)) continue;
                string json = Encoding.UTF8.GetString(result.Buffer);
                var packet = JsonUtil.Deserialize<NetworkPacket>(json);

                if (isExiting || packet == null || string.IsNullOrWhiteSpace(packet.Id) || packet.Id == myId)
                    continue;

                if (packet.Type == "room_close" && !string.IsNullOrWhiteSpace(packet.RoomId))
                {
                    Dispatcher.Invoke(() => HandleRemoteRoomClosed(packet.RoomId!, packet.Text ?? "Oda", packet.Name ?? "Sahibi"));
                }
                else if (packet.Type == "hello" && !string.IsNullOrWhiteSpace(packet.Name))
                {
                    Dispatcher.Invoke(() =>
                    {
                        if (IsUserGloballyKicked(packet.Id!))
                        {
                            peers.Remove(packet.Id!);
                            RefreshUsers();
                            return;
                        }

                        int port = packet.ListenPort == 0 ? ChatPort : packet.ListenPort;
                        if (port < ChatPort || port > LastChatPort) return;
                        bool local = socket == localDiscovery;
                        if (local && (!IPAddress.IsLoopback(result.RemoteEndPoint.Address) || result.RemoteEndPoint.Port != port)) return;
                        peers.TryGetValue(packet.Id!, out var previous);
                        if (!local && previous != null && IPAddress.IsLoopback(previous.Address) &&
                            DateTime.Now - previous.LastSeen < TimeSpan.FromSeconds(9)) return;
                        var thumb = packet.ProfileThumb is { Length: >0 and <=6144 } ? packet.ProfileThumb : null;
                        bool sameImage = previous != null && previous.PhotoBytes.AsSpan().SequenceEqual(thumb);
                        bool sameSymbol = previous?.Symbol == packet.ProfileSymbol;
                        var photo = sameImage && sameSymbol ? previous?.Photo : null;
                        if (photo == null && thumb == null && packet.ProfileSymbol is { } symbol &&
                            AvatarPresets.Any(a => a.Id == symbol) && ProfilePicture(symbol) is { } portrait)
                        {
                            photo = new ImageBrush(portrait) { Stretch = Stretch.UniformToFill };
                            photo.Freeze();
                        }
                        if (photo == null && thumb != null && DecodeImagePreview(thumb) is { PixelWidth: <= 96, PixelHeight: <= 96 } bitmap)
                        {
                            photo = new System.Windows.Media.ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
                            photo.Freeze();
                        }
                        string snapshot = packet.Rooms == null ? "" : JsonUtil.Serialize(packet.Rooms);
                        int frame = packet.ProfileFrame > 0 && packet.ProfileFrame <= AvatarPresets.Length + 4 &&
                            packet.ProfileFrame != MatchCoverFrame ? packet.ProfileFrame : 0;
                        bool avatarChanged = !sameImage || !sameSymbol || previous?.SymbolColor != packet.ProfileColor ||
                            previous?.AvatarFrame != frame;
                        bool changed = previous == null || previous.Name != packet.Name || previous.IsAdmin != packet.IsAdmin ||
                            previous.AdminColorHex != packet.AdminColorHex || previous.RoomsSnapshot != snapshot ||
                            previous.ListenPort != port || !previous.Address.Equals(result.RemoteEndPoint.Address) || avatarChanged;
                        peers[packet.Id!] = new PeerInfo
                        {
                            Id = packet.Id!,
                            Name = packet.Name!,
                            IsAdmin = packet.IsAdmin,
                            AdminColorHex = packet.AdminColorHex,
                            SupportsReceipts = packet.SupportsReceipts,
                            FileReceipts = packet.FileReceipts,
                            AvatarFrame = frame,
                            PhotoBytes = thumb, Photo = photo, Symbol = packet.ProfileSymbol, SymbolColor = packet.ProfileColor,
                            RoomsSnapshot = snapshot,
                            Address = result.RemoteEndPoint.Address, ListenPort = port,
                            LastSeen = DateTime.Now
                        };

                        if (changed && sessions.TryGetValue($"dm_{packet.Id}", out var dmSession))
                        {
                            dmSession.Title = $"💬 {FormatDisplayName(packet.Name!, packet.IsAdmin)}";
                            if (dmSession.HeaderStack?.Children[0] is TextBlock title) title.Text = dmSession.Title;
                            if (dmSession.HeaderStack?.Children[1] is TextBlock subtitle) subtitle.Text = $"Özel sohbet • {result.RemoteEndPoint.Address}";
                        }
                        if (avatarChanged)
                            foreach (var chat in sessions.Values)
                                SyncSessionAvatars(chat, chat.Messages.Where(m => m.SenderId == packet.Id));

                        MergeAnnouncedRooms(packet.Rooms, packet.Id!);
                        if (packet.ActiveRooms != null)
                        {
                            foreach (var id in joinedRoomIds.Where(id => id != GeneralRoomId).ToArray())
                            {
                                var members = GetOrCreateRoomMembers(id);
                                bool present = packet.ActiveRooms.Contains(id) && knownRooms.TryGetValue(id, out var room)
                                    && !room.KickedUserIds.Contains(packet.Id!);
                                if (present) changed |= members.Add(packet.Id!);
                                else if (members.Remove(packet.Id!)) { changed = true; ForgetPublicFileRecipient(packet.Id!, id); }
                                bool live = present && packet.LiveRooms?.Contains(id) == true;
                                if (live != IsUserSharingScreenInRoom(id, packet.Id!))
                                    HandleRemoteScreenShareState(id, packet.Id!, packet.Name!, live ? "start" : "stop");
                            }
                        }
                        _ = ReplaySharedFileOffersAsync(peers[packet.Id!]);
                        if (changed)
                        {
                            RefreshUsers();
                            RefreshRoomsList();
                            RefreshAllRoomMemberLists();
                        }
                    });
                }
                else if (packet.Type == "rooms")
                {
                    Dispatcher.Invoke(() =>
                    {
                        MergeAnnouncedRooms(packet.Rooms, packet.Id!);
                        RefreshRoomsList();
                        RefreshAllRoomMemberLists();
                    });
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(300, token); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    // =====================================================================
    //  TCP DİNLEYİCİ
    // =====================================================================

    private async Task ListenForTcp(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                var client = await tcp!.AcceptTcpClientAsync(token);
                _ = ProcessClient(client);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(300, token); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task ProcessClient(TcpClient client)
    {
        using (client)
        {
            try
            {
                using NetworkStream stream = client.GetStream();
                // JSON başlığından sonra aynı TCP okumasıyla gelen dosya baytlarını koru.
                // StreamReader, satırın ötesindeki ikili veriyi kendi tamponuna alabiliyordu.
                var (line, bodyPrefix) = await ReadTcpHeaderAsync(stream);
                if (string.IsNullOrWhiteSpace(line))
                    return;

                var packet = JsonUtil.Deserialize<NetworkPacket>(line);
                if (isExiting || packet == null || string.IsNullOrWhiteSpace(packet.Id) || packet.Id == myId)
                    return;

                if (packet.ReceiverId != null && packet.ReceiverId != myId) return;
                if (packet.Type is "delete_message" or "room_close" or "room_kick" or "room_mute"
                    or "room_join" or "room_leave" or "admin_grant" or "admin_revoke"
                    or "grant_perms" or "revoke_perms")
                {
                    if (packet.Type is "admin_grant" or "admin_revoke" or "grant_perms" or "revoke_perms")
                    {
                        if (packet.TargetId != myId || client.Client.RemoteEndPoint is not IPEndPoint grantSource) return;
                        Dispatcher.Invoke(() =>
                        {
                            if (peers.TryGetValue(packet.Id, out var issuer) && issuer.IsAdmin && issuer.Address.Equals(grantSource.Address))
                                HandleControlPacket(packet);
                        });
                        return;
                    }
                    Dispatcher.Invoke(() => HandleControlPacket(packet));
                    return;
                }

                if (packet.Type is "private_offer" or "private_end")
                {
                    if (packet.TargetId != myId || packet.RoomId is not { Length: 40 } key ||
                        !key.StartsWith("private:", StringComparison.Ordinal) || !Guid.TryParseExact(key[8..], "N", out _) ||
                        !peers.TryGetValue(packet.Id, out var directPeer) ||
                        client.Client.RemoteEndPoint is not IPEndPoint origin || !origin.Address.Equals(directPeer.Address)) return;
                    if (packet.Type == "private_offer")
                        await ReceivePrivateOfferAsync(stream, key, directPeer);
                    else if (pendingPrivateOffer is { } pending && pending.Id == key && pending.Peer == packet.Id)
                        pending.Deadline.Cancel();
                    else if (privateStreams.TryGetValue(key, out var link) && link.Peer == packet.Id)
                        EndPrivateStream(link.Session, false);
                    return;
                }

                if (packet.Type is "assist_offer" or "assist_request")
                {
                    if (packet.TargetId == myId && packet.RoomId is { Length: > 0 } helpRoom &&
                        packet.SequenceId is { Length: 32 } linkKey && peers.TryGetValue(packet.Id, out var helper) &&
                        client.Client.RemoteEndPoint is IPEndPoint helpOrigin && helper.Address.Equals(helpOrigin.Address))
                        await RunAssistanceAsync(helpRoom, packet.Id, packet.Type == "assist_request", stream, linkKey);
                    return;
                }

                if (packet.Type == "screen_watch")
                {
                    if (packet.TargetId == myId && packet.RoomId is { Length: > 0 } watchRoom &&
                        client.Client.RemoteEndPoint is IPEndPoint endpoint)
                    {
                        client.NoDelay = true;
                        await ServeScreenAsync(stream, watchRoom, packet.Id!, endpoint.Address, packet.SequenceId);
                    }
                    return;
                }

                if (packet.Type == "screen_state")
                {
                    HandleRemoteScreenShareState(
                        packet.RoomId ?? "",
                        packet.Id ?? "",
                        packet.Name ?? "Kullanıcı",
                        packet.Text ?? "stop");
                    return;
                }

                if (packet.Type == "screen_frame")
                {
                    HandleLegacyScreenFrame(packet.RoomId ?? "", packet.Id ?? "");
                    return;
                }

                if (packet.Type == "history_request")
                {
                    // Oda sahibi (veya yetkili) kendi geçmiş dosyasından son N mesajı isteyene döner.
                    await HandleHistoryRequest(packet);
                    return;
                }

                if (packet.Type == "history_response")
                {
                    Dispatcher.Invoke(() => HandleHistoryResponse(packet));
                    return;
                }

                bool isDirect = !string.IsNullOrWhiteSpace(packet.TargetId);
                if (isDirect && packet.TargetId != myId)
                    return;

                string roomId = string.IsNullOrWhiteSpace(packet.RoomId) ? GeneralRoomId : packet.RoomId!;
                if (!isDirect && roomId != GeneralRoomId && !joinedRoomIds.Contains(roomId))
                    return;

                if (!isDirect && roomId != GeneralRoomId && knownRooms.TryGetValue(roomId, out var msgRoom))
                {
                    if (msgRoom.KickedUserIds.Contains(packet.Id) || msgRoom.MutedUserIds.Contains(packet.Id))
                        return;
                }

                string senderName = FormatDisplayName(packet.Name ?? "Bilinmeyen", packet.IsAdmin);
                string pktMsgId = string.IsNullOrWhiteSpace(packet.MessageId)
                    ? Guid.NewGuid().ToString("N")
                    : packet.MessageId!;

                if (packet.Type == "edit_message")
                {
                    if (string.IsNullOrWhiteSpace(packet.Text) || packet.Revision <= 0 ||
                        !peers.TryGetValue(packet.Id, out var author) || client.Client.RemoteEndPoint is not IPEndPoint source ||
                        !author.Address.Equals(source.Address) || IsUserGloballyMuted(packet.Id) || IsUserGloballyKicked(packet.Id)) return;
                    string key = isDirect ? $"dm_{packet.Id}" : roomId;
                    if (!sessions.TryGetValue(key, out var target)) return;
                    var row = target.Messages.FirstOrDefault(m => m.MessageId == pktMsgId && m.SenderId == packet.Id && !m.IsMine);
                    if (row == null || row.IsFileCard || row.IsSystem) return;
                    ApplyEdit(target, row, packet.Text, packet.Revision);
                    if (packet.SupportsReceipts) await stream.WriteAsync(new byte[] { 1 });
                    return;
                }

                if (packet.Type == "reaction")
                {
                    Dispatcher.Invoke(() =>
                    {
                        if (IsUserGloballyKicked(packet.Id!) || IsUserGloballyMuted(packet.Id!) ||
                            (!isDirect && roomId != GeneralRoomId &&
                             (!roomMemberIds.TryGetValue(roomId, out var members) || !members.Contains(packet.Id!))))
                            return;
                        var session = isDirect ? sessions.GetValueOrDefault($"dm_{packet.Id}")
                            : roomId == GeneralRoomId ? generalSession : sessions.GetValueOrDefault(roomId);
                        if (session != null && packet.Reaction is { } reaction &&
                            !string.IsNullOrWhiteSpace(packet.MessageId))
                            ReceiveReaction(session, packet.MessageId!, reaction with { Name = senderName });
                    });
                    return;
                }

                if (packet.Type == "typing")
                {
                    Dispatcher.Invoke(() =>
                    {
                        // Yazma bildirimi başka bir sekmeyi kendiliğinden açmasın
                        // veya genel sohbette yanlış gösterilmesin.
                        var session = isDirect
                            ? sessions.GetValueOrDefault($"dm_{packet.Id}")
                            : roomId == GeneralRoomId ? generalSession : sessions.GetValueOrDefault(roomId);
                        ShowTypingIndicator(session, packet.Id!, senderName);
                    });
                    return;
                }

                if (packet.Type == "message" && !string.IsNullOrWhiteSpace(packet.Text))
                {
                    bool accepted = Dispatcher.Invoke(() =>
                    {
                        // Only replayed file captions carry an original send time.
                        if (!isDirect && packet.SendBatchId != null && !packet.SupportsReceipts &&
                            packet.SentAt.HasValue && PredatesLocalClear(packet.SentAt)) return false;
                        var session = ResolveIncomingSession(isDirect, packet.Id!, senderName, roomId);
                        if (session == null || IsUserGloballyKicked(packet.Id!) || IsUserGloballyMuted(packet.Id!)) return false;
                        HideTypingIndicator(session, packet.Id!);
                        AddMessage(session, senderName, packet.Text!, isMine: false,
                            playNotification: true, sentAt: packet.SentAt, customTime: packet.Time, senderId: packet.Id,
                            senderIsAdmin: packet.IsAdmin, senderColorHex: packet.AdminColorHex,
                            messageId: pktMsgId, sendBatchId: packet.SendBatchId, sendBatchIndex: packet.SendBatchIndex, reply: packet.Reply, reactions: packet.ReactionSnapshot);
                        return session.Messages.Any(m => m.MessageId == pktMsgId && m.SenderId == packet.Id);
                    });
                    if (accepted && packet.SupportsReceipts)
                        await stream.WriteAsync(new byte[] { 1 });
                }
                else if (packet.Type == "file_offer" &&
                         !string.IsNullOrWhiteSpace(packet.FileName) &&
                         packet.FileSize >= 0 &&
                         packet.FileSize <= MaxFileSizeBytes)
                {
                    bool accepted = Dispatcher.Invoke(() =>
                    {
                        if (!isDirect && packet.SentAt.HasValue && PredatesLocalClear(packet.SentAt) &&
                            (!packet.FileReceipts || packet.IsReplay)) return false;
                        var session = ResolveIncomingSession(isDirect, packet.Id!, senderName, roomId);
                        if (session == null || IsUserGloballyMuted(packet.Id!) || IsUserGloballyKicked(packet.Id!)) return false;
                            AddFileCardMessage(session, packet.FileName!, packet.FileSize, packet.Id!, packet.Name!, pktMsgId, sentAt: packet.SentAt, customTime: packet.Time, allowOwnerRefresh: true, sendBatchId: packet.SendBatchId, sendBatchIndex: packet.SendBatchIndex, reply: packet.Reply, reactions: packet.ReactionSnapshot, imagePreviewBytes: packet.ImagePreviewBytes);
                        return session.Messages.Any(m => m.IsFileCard && m.MessageId == pktMsgId && m.FileSenderId == packet.Id);
                    });
                    if (accepted && packet.FileReceipts) await stream.WriteAsync(new byte[] { 1 });
                }
                else if (packet.Type == "file_request")
                {
                    if (packet.TargetId != myId || string.IsNullOrWhiteSpace(packet.MessageId))
                        return;
                    var authorized = Dispatcher.Invoke(() => AuthorizedFileRequest(pktMsgId, roomId, packet.Id!));
                    string? filePath = authorized?.Path;
                    long offeredSize = authorized?.Size ?? 0;
                    if (client.Client.RemoteEndPoint is not IPEndPoint originFile || !peers.TryGetValue(packet.Id, out var requester) || !requester.Address.Equals(originFile.Address))
                        return;
                    if (string.IsNullOrEmpty(filePath))
                        await SendFileErrorAsync(requester, packet, "Dosya artık paylaşımda değil. Sahibinden yeniden göndermesini iste.");
                    else
                        await StreamFileToPeerAsync(requester, packet, filePath, offeredSize);
                }
                else if (packet.Type == "file_chunk")
                {
                    if (packet.TargetId != myId || string.IsNullOrWhiteSpace(packet.MessageId))
                        return;
                    // Yanıt hedefli bir TCP paketi olsa da özel sohbet değildir:
                    // mesaj kimliği ve gönderen üzerinden ilk isteğin oturumunu bul.
                    var session = Dispatcher.Invoke(() => FindPendingFileDownload(packet));
                    if (session != null)
                        await ReceiveFileWithoutDialog(stream, session, packet, bodyPrefix);
                }
                else if (packet.Type == "file_error" && packet.TargetId == myId)
                {
                    Dispatcher.Invoke(() =>
                    {
                        var session = FindPendingFileDownload(packet);
                        if (session is { DownloadReceiving: false })
                            session.DownloadCompletion?.TrySetException(new IOException(packet.Text ?? "Dosya aktarımı başlatılamadı."));
                    });
                }
            }
            catch
            {
            }
        }
    }

    private static async Task<(string? Header, ReadOnlyMemory<byte> BodyPrefix)> ReadTcpHeaderAsync(NetworkStream stream)
    {
        using var header = new MemoryStream();
        byte[] buffer = new byte[8192];
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (true)
        {
            int count = await stream.ReadAsync(buffer.AsMemory(), limit.Token);
            if (header.Length + count > 16 * 1024 * 1024) throw new InvalidDataException("Mesaj başlığı çok uzun.");
            if (count == 0)
                return (header.Length == 0 ? null : Encoding.UTF8.GetString(header.ToArray()).TrimStart('\uFEFF').TrimEnd('\r'),
                    ReadOnlyMemory<byte>.Empty);

            int newline = Array.IndexOf(buffer, (byte)'\n', 0, count);
            if (newline < 0)
            {
                header.Write(buffer, 0, count);
                continue;
            }

            header.Write(buffer, 0, newline);
            string line = Encoding.UTF8.GetString(header.GetBuffer(), 0, (int)header.Length).TrimStart('\uFEFF').TrimEnd('\r');
            return (line, buffer.AsMemory(newline + 1, count - newline - 1));
        }
    }

    private ChatSession? FindPendingFileDownload(NetworkPacket packet)
    {
        return sessions.Values.FirstOrDefault(s => s.DownloadMessage is { } message &&
            s.DownloadCancellation is { IsCancellationRequested: false } &&
            s.DownloadCompletion?.Task.IsCompleted == false &&
            message.MessageId == packet.MessageId && message.FileSenderId == packet.Id &&
            (string.IsNullOrEmpty(packet.FileRequestId) || s.DownloadRequestId == packet.FileRequestId));
    }

    private void HandleControlPacket(NetworkPacket packet)
    {
        switch (packet.Type)
        {
            case "delete_message":
                if (!string.IsNullOrWhiteSpace(packet.MessageId))
                {
                    string targetSessionId = string.IsNullOrWhiteSpace(packet.TargetId)
                        ? (string.IsNullOrWhiteSpace(packet.RoomId) ? GeneralRoomId : packet.RoomId!)
                        : $"dm_{packet.Id}";
                    RemoveMessageById(targetSessionId, packet.MessageId!, persistHistory: true);
                }
                break;

            case "room_close":
                if (!string.IsNullOrWhiteSpace(packet.RoomId))
                    HandleRemoteRoomClosed(packet.RoomId!, packet.Text ?? "Oda", packet.Name ?? "Sahibi");
                break;

            case "room_kick":
                if (!string.IsNullOrWhiteSpace(packet.TargetId))
                {
                    if (string.IsNullOrWhiteSpace(packet.RoomId))
                        HandleGlobalKickPacket(packet);
                    else if (packet.TargetId == myId)
                        HandleKickedFromRoom(packet);
                }
                break;

            case "room_mute":
                if (!string.IsNullOrWhiteSpace(packet.TargetId))
                {
                    if (string.IsNullOrWhiteSpace(packet.RoomId))
                        HandleGlobalMutePacket(packet);
                    else if (packet.TargetId == myId)
                        HandleMutedInRoom(packet);
                }
                break;

            case "room_join":
                if (!string.IsNullOrWhiteSpace(packet.RoomId) && !string.IsNullOrWhiteSpace(packet.Id))
                {
                    GetOrCreateRoomMembers(packet.RoomId!).Add(packet.Id!);
                    if (joinedRoomIds.Contains(packet.RoomId!) && packet.Text != "joined" &&
                        peers.TryGetValue(packet.Id!, out var newcomer))
                    {
                        _ = SendTcpPacketAsync(newcomer, new NetworkPacket
                        {
                            Type = "room_join", Id = myId, Name = username, RoomId = packet.RoomId, Text = "joined"
                        });
                        if (myScreenShareTimers.ContainsKey(packet.RoomId!))
                            _ = SendScreenStateAsync(packet.RoomId!, newcomer, true);
                    }
                    if (peers.TryGetValue(packet.Id!, out var joinedPeer))
                        _ = ReplaySharedFileOffersAsync(joinedPeer, packet.RoomId);
                    RefreshRoomsList();
                    RefreshAllRoomMemberLists();
                }
                break;

            case "room_leave":
                if (!string.IsNullOrWhiteSpace(packet.RoomId) && !string.IsNullOrWhiteSpace(packet.Id))
                {
                    if (roomMemberIds.TryGetValue(packet.RoomId!, out var members))
                        members.Remove(packet.Id!);
                    ForgetPublicFileRecipient(packet.Id!, packet.RoomId);
                    if (roomScreenSharers.TryGetValue(packet.RoomId!, out var sharers))
                        sharers.Remove(packet.Id!);
                    if (sessions.TryGetValue(packet.RoomId!, out var s) &&
                        string.Equals(s.WatchingPeerId, packet.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        CloseScreenShareViewer(s);
                    }
                    RefreshRoomsList();
                    RefreshAllRoomMemberLists();
                }
                break;

            case "admin_grant":
            case "grant_perms":
                HandleGrantPacket(packet);
                break;

            case "admin_revoke":
            case "revoke_perms":
                HandleRevokePacket(packet);
                break;
        }
    }

    // =====================================================================
    //  MESAJ GEÇMİŞİ (HISTORY)
    // =====================================================================

    private const int HistorySendLimit = 100;

    private static HistoryEntry ToSharedHistoryEntry(HistoryEntry entry) => new()
    {
        MessageId = entry.MessageId,
        SendBatchId = entry.SendBatchId,
        SendBatchIndex = entry.SendBatchIndex,
        SessionId = entry.SessionId,
        RoomId = entry.RoomId,
        SessionTitle = entry.SessionTitle,
        Name = entry.Name,
        Text = entry.Text,
        Time = entry.Time,
        SentAt = entry.SentAt,
        Revision = entry.Revision,
        SenderId = entry.SenderId,
        IsMine = false,
        IsSystem = entry.IsSystem,
        SenderIsAdmin = entry.SenderIsAdmin,
        SenderColorHex = entry.SenderColorHex,
        IsFileCard = entry.IsFileCard,
        FileName = entry.FileName,
        FileSize = entry.FileSize,
        FileSenderId = entry.FileSenderId,
        ImagePreviewBytes = entry.ImagePreviewBytes,
        Reply = entry.Reply,
        Reactions = entry.Reactions?.ToList()
        // LocalFilePath is deliberately not copied to a network response.
    };

    private async Task HandleHistoryRequest(NetworkPacket packet)
    {
        if (string.IsNullOrWhiteSpace(packet.RoomId) || string.IsNullOrWhiteSpace(packet.Id) ||
            packet.TargetId != packet.Id)
            return;

        var peer = Dispatcher.Invoke(() =>
            CanReceiveSharedFile(packet.RoomId!, null, packet.Id!)
                ? peers.GetValueOrDefault(packet.Id!) : null);
        if (peer == null)
            return;

        List<HistoryEntry> entries;
        lock (historyLock)
        {
            entries = historyEntries
                .Where(e => string.Equals(e.RoomId, packet.RoomId, StringComparison.OrdinalIgnoreCase) &&
                            string.IsNullOrWhiteSpace(e.TargetPeerId) &&
                            e.SessionId?.StartsWith("dm_", StringComparison.OrdinalIgnoreCase) != true &&
                            !e.IsSystem && !e.Deleted)
                .TakeLast(HistorySendLimit)
                .Select(ToSharedHistoryEntry)
                .ToList();
        }

        var response = new NetworkPacket
        {
            Type = "history_response",
            Id = myId,
            Name = username,
            RoomId = packet.RoomId,
            TargetId = packet.Id,
            Text = JsonUtil.Serialize(entries)
        };
        await SendTcpPacketAsync(peer, response);
    }

    private void HandleHistoryResponse(NetworkPacket packet)
    {
        if (string.IsNullOrWhiteSpace(packet.RoomId) || string.IsNullOrWhiteSpace(packet.Text) ||
            packet.TargetId != myId || !joinedRoomIds.Contains(packet.RoomId))
            return;

        var session = ResolveIncomingSession(false, packet.Id ?? "", packet.Name ?? "Kullanıcı", packet.RoomId);
        if (session == null)
            return;

        var entries = JsonUtil.Deserialize<List<HistoryEntry>>(packet.Text);
        if (entries == null || entries.Count == 0)
            return;

        // Aynı mesajın çift eklenmesini engelle: zaten varsa ekleme.
        var existingIds = new HashSet<string>(session.Messages.Select(m => m.MessageId));

        foreach (var e in entries)
        {
            if (PredatesLocalClear(e.SentAt) || string.IsNullOrWhiteSpace(e.MessageId) ||
                !string.Equals(e.RoomId, packet.RoomId, StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrWhiteSpace(e.TargetPeerId) || e.SessionId?.StartsWith("dm_", StringComparison.OrdinalIgnoreCase) == true)
                continue;
            if (historyEntries.Any(h => h.Deleted && h.SessionId == session.SessionId && h.MessageId == e.MessageId)) continue;
            if (!existingIds.Add(e.MessageId))
            {
                var existing = session.Messages.FirstOrDefault(m => m.MessageId == e.MessageId);
                if (existing != null && !existing.IsMine && e.SenderId == packet.Id && existing.SenderId == packet.Id &&
                    !string.IsNullOrWhiteSpace(e.Text)) ApplyEdit(session, existing, e.Text, e.Revision);
                if (existing != null && existing.IsFileCard && e.IsFileCard && existing.FileSenderId == e.FileSenderId &&
                    existing.FileSize == e.FileSize && string.Equals(existing.FileName, e.FileName, StringComparison.OrdinalIgnoreCase))
                    UpdateFileImagePreview(session, existing, e.ImagePreviewBytes);
                if (existing != null && e.Reactions != null)
                {
                    foreach (var reaction in e.Reactions.Take(2048))
                        if (reaction != null) ReceiveReaction(session, e.MessageId, reaction, persist: false);
                    PersistReactionState(session, existing);
                }
                continue;
            }

            if (e.IsFileCard)
            {
                if (string.IsNullOrWhiteSpace(e.FileName) || string.IsNullOrWhiteSpace(e.FileSenderId) ||
                    e.FileSize < 0 || e.FileSize > MaxFileSizeBytes)
                    continue;
                AddFileCardMessage(session, e.FileName, e.FileSize,
                    e.FileSenderId ?? "", e.Name ?? "", e.MessageId,
                    isMine: e.FileSenderId == myId, sentAt: e.SentAt, customTime: e.Time, sendBatchId: e.SendBatchId, sendBatchIndex: e.SendBatchIndex, batchSenderId: e.SenderId, reply: e.Reply, reactions: e.Reactions, imagePreviewBytes: e.ImagePreviewBytes);
                continue;
            }

            AddMessage(session, e.Name ?? "", e.Text ?? "",
                isMine: e.SenderId == myId, isSystem: e.IsSystem, playNotification: false,
                revision: e.Revision, sentAt: e.SentAt, saveToHistory: true, customTime: e.Time,
                senderId: (e.SenderId ?? ""),
                senderIsAdmin: e.SenderIsAdmin, senderColorHex: e.SenderColorHex,
                messageId: e.MessageId, sendBatchId: e.SendBatchId, sendBatchIndex: e.SendBatchIndex, reply: e.Reply, reactions: e.Reactions);
        }

    }


    private async void HandleGlobalKickPacket(NetworkPacket packet)
    {
        string targetId = packet.TargetId!;
        bool isUnkick = packet.IsMuted;

        if (isUnkick)
            globallyKickedUserIds.Remove(targetId);
        else
            globallyKickedUserIds.Add(targetId);

        if (targetId == myId && !IsPrivileged)
        {
            if (isUnkick)
            {
                AddSystemMessage(generalSession, $"{packet.Name ?? "Yönetici"} kick kaldırma işlemini uyguladı.");
            }
            else
            {
                MessageBox.Show(
                    $"{packet.Name ?? "Yönetici"} tarafından sunucudan kicklendin. Uygulama kapatılıyor.",
                    "CHAT");

                isExiting = true;
                _ownedRoomsNotifiedOnClose = true;
                try
                {
                    await CloseOwnedRoomsOnExitAsync();
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                StopNetwork();
                Application.Current?.Shutdown();
                return;
            }
        }

        RefreshUsers();
        RefreshRoomsList();
        RefreshAllRoomMemberLists();
    }

    private void HandleGlobalMutePacket(NetworkPacket packet)
    {
        string targetId = packet.TargetId!;
        bool muted = packet.IsMuted;

        if (muted)
            globallyMutedUserIds.Add(targetId);
        else
            globallyMutedUserIds.Remove(targetId);

        if (targetId == myId)
        {
            foreach (var session in sessions.Values)
            {
                if (session.InputBox != null)
                    session.InputBox.IsEnabled = !muted || IsPrivileged;

                AddSystemMessage(session, muted
                    ? "Yönetici tarafından susturuldun. Hiçbir odada mesaj yazamaz ve dosya gönderemezsin."
                    : "Susturman kaldırıldı.");
            }
        }

        RefreshUsers();
        RefreshRoomsList();
        RefreshAllRoomMemberLists();
    }

    private void HandleKickedFromRoom(NetworkPacket packet)
    {
        string roomId = packet.RoomId!;
        StopScreenShareCapture(roomId);
        roomScreenSharers.Remove(roomId);

        if (knownRooms.TryGetValue(roomId, out var kRoom))
            kRoom.KickedUserIds.Add(myId);

        joinedRoomIds.Remove(roomId);
        if (roomMemberIds.TryGetValue(roomId, out var kMembers))
            kMembers.Remove(myId);

        if (sessions.TryGetValue(roomId, out var kSession))
        {
            CloseScreenShareViewer(kSession);
            sessions.Remove(roomId);
            ChatTabs.Items.Remove(kSession.Tab);
        }

        RefreshRoomsList();
        if (generalSession != null)
            ChatTabs.SelectedItem = generalSession.Tab;

        MessageBox.Show(
            $"'{packet.Text ?? "Oda"}' odasından {packet.Name ?? "Yönetici"} tarafından atıldın.",
            "CHAT");
    }

    private void HandleMutedInRoom(NetworkPacket packet)
    {
        string roomId = packet.RoomId!;
        if (knownRooms.TryGetValue(roomId, out var mRoom))
        {
            if (packet.IsMuted)
                mRoom.MutedUserIds.Add(myId);
            else
                mRoom.MutedUserIds.Remove(myId);
        }

        if (sessions.TryGetValue(roomId, out var mSession))
        {
            bool locked = (packet.IsMuted || AmIGloballyMuted) && !IsPrivileged;
            if (mSession.InputBox != null)
            {
                mSession.InputBox.IsEnabled = !locked;
            }

            AddSystemMessage(mSession, packet.IsMuted
                ? "Bu odada susturuldun. Mesaj gönderemezsin."
                : "Bu odadaki susturman kaldırıldı.");
        }
    }

    private static string GetUniqueFilePath(string folder, string fileName)
    {
        string safe = string.IsNullOrWhiteSpace(fileName) ? "dosya" : Path.GetFileName(fileName);
        string fullPath = Path.Combine(folder, safe);
        if (!File.Exists(fullPath))
            return fullPath;

        string baseName = Path.GetFileNameWithoutExtension(safe);
        string ext = Path.GetExtension(safe);
        int idx = 1;
        while (true)
        {
            string candidate = Path.Combine(folder, $"{baseName} ({idx}){ext}");
            if (!File.Exists(candidate))
                return candidate;
            idx++;
        }
    }

    private async Task ReceiveFileWithoutDialog(NetworkStream stream, ChatSession session, NetworkPacket packet,
        ReadOnlyMemory<byte> bodyPrefix)
    {
        bool claimed = Dispatcher.Invoke(() =>
        {
            if (session.DownloadReceiving || FindPendingFileDownload(packet) != session)
                return false;
            session.DownloadReceiving = true;
            return true;
        });
        if (!claimed)
            return;

        var download = session.DownloadCancellation!;
        var completion = session.DownloadCompletion!;
        var token = download.Token;
        string? partialPath = null;
        string? savedPath = null;
        Exception? failure = null;
        try
        {
            var message = session.DownloadMessage!;
            if (packet.FileSize < 0 || packet.FileSize > MaxFileSizeBytes ||
                packet.FileSize != message.FileSize || packet.FileName != message.FileName ||
                bodyPrefix.Length > packet.FileSize)
                throw new IOException("Paylaşılan dosya bilgileri değişmiş veya geçersiz.");

            string safeName = Path.GetFileName(message.FileName ?? "");
            if (string.IsNullOrWhiteSpace(safeName) || safeName != message.FileName ||
                safeName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new IOException("Geçersiz dosya adı.");

            string saveFolder = DownloadDirectory;
            Directory.CreateDirectory(saveFolder);
            partialPath = Path.Combine(saveFolder, $".{Guid.NewGuid():N}.part");
            download.CancelAfter(TimeSpan.FromSeconds(30));
            token.ThrowIfCancellationRequested();
            long total = packet.FileSize;
            long received = bodyPrefix.Length;
            byte[] buffer = new byte[ChunkSizeBytes];
            DateTime lastUiUpdate = DateTime.MinValue;
            long startedAt = Environment.TickCount64;
            UpdateFileDownloadProgress(session, "İndiriliyor...", 0);

            await using (var fs = new FileStream(partialPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                ChunkSizeBytes, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                if (!bodyPrefix.IsEmpty)
                    await fs.WriteAsync(bodyPrefix, token);
                while (received < total)
                {
                    int toRead = (int)Math.Min(buffer.Length, total - received);
                    int read = await stream.ReadAsync(buffer.AsMemory(0, toRead), token);
                    if (read == 0)
                        throw new IOException("Bağlantı kesildi; dosyanın tamamı alınamadı.");

                    await fs.WriteAsync(buffer.AsMemory(0, read), token);
                    received += read;
                    download.CancelAfter(TimeSpan.FromSeconds(30));
                    if ((DateTime.Now - lastUiUpdate).TotalMilliseconds >= 100 || received == total)
                    {
                        double rate = received * 1000d / Math.Max(1L, Environment.TickCount64 - startedAt);
                        double seconds = (total - received) / Math.Max(1, rate);
                        UpdateFileDownloadProgress(session, $"{rate / 1048576:0.0} MB/sn · {Math.Ceiling(seconds):0} sn kaldı", (double)received / total * 100);
                        lastUiUpdate = DateTime.Now;
                    }
                }
                await fs.FlushAsync(token);
                if (fs.Length != total)
                    throw new IOException("Dosya boyutu doğrulanamadı.");
            }

            token.ThrowIfCancellationRequested();
            string targetPath = GetUniqueFilePath(saveFolder, safeName);
            File.Move(partialPath, targetPath);
            partialPath = null;
            savedPath = targetPath;
            UpdateFileDownloadProgress(session, "Tamamlandı", 100);
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            if (partialPath != null)
            {
                try { File.Delete(partialPath); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[FileDownload] {ex.Message}"); }
            }
            if (savedPath != null)
                completion.TrySetResult(savedPath);
            else if (failure is OperationCanceledException || token.IsCancellationRequested)
                completion.TrySetCanceled(token);
            else
                completion.TrySetException(failure ?? new IOException("Dosya aktarımı tamamlanamadı."));
        }
    }

    private ChatSession? ResolveIncomingSession(bool isDirect, string senderId, string senderName, string roomId)
    {
        if (isDirect)
            return GetOrCreatePeerSession(senderId, senderName);

        if (roomId == GeneralRoomId)
            return generalSession;

        if (sessions.TryGetValue(roomId, out var existingRoomSession))
            return existingRoomSession;

        if (knownRooms.TryGetValue(roomId, out var roomInfo))
        {
            var s = CreateSessionTab(
                sessionId: roomInfo.RoomId,
                roomId: roomInfo.RoomId,
                title: $"{(roomInfo.IsLocked ? "🔒" : "🔓")} {roomInfo.Name}",
                subtitle: roomInfo.IsLocked
                    ? "Şifreli oda • Yalnızca bu odadakiler görür"
                    : "Açık oda • Yalnızca bu odadakiler görür",
                targetPeerId: null,
                closable: true);
            if (s.CloseRoomButton != null)
                s.CloseRoomButton.Visibility = CanCloseRoom(roomInfo) ? Visibility.Visible : Visibility.Collapsed;
            RefreshRoomMemberList(s);
            return s;
        }

        return null;
    }

    private ChatSession GetOrCreatePeerSession(string peerId, string peerName)
    {
        string sessionId = $"dm_{peerId}";
        if (sessions.TryGetValue(sessionId, out var existing))
            return existing;

        string addrText = peers.TryGetValue(peerId, out var p) ? p.Address.ToString() : "Yerel ağ";
        return CreateSessionTab(
            sessionId: sessionId,
            roomId: GeneralRoomId,
            title: $"💬 {peerName}",
            subtitle: $"Özel sohbet • {addrText}",
            targetPeerId: peerId,
            closable: true, select: false);
    }

    private List<PeerInfo> GetTargetPeers(ChatSession session)
    {
        if (session.TargetPeerId == myId) return new List<PeerInfo>();
        if (!string.IsNullOrWhiteSpace(session.TargetPeerId))
        {
            return peers.TryGetValue(session.TargetPeerId!, out var target)
                ? [target]
                : [];
        }

        return peers.Values.Where(p => CanReceiveSharedFile(session.RoomId, null, p.Id)).ToList();
    }

    // =====================================================================
    //  GÖNDERME
    // =====================================================================

    private void ApplyEdit(ChatSession session, ChatMessage message, string text, long revision)
    {
        if (revision <= message.Revision || message.IsSystem || message.IsFileCard) return;
        var code = DetectCode(text);
        message.CodeLanguage = code.Language;
        message.CodeText = code.Text;
        message.Text = text;
        message.Revision = revision;
        lock (historyLock)
        {
            var stored = historyEntries.FirstOrDefault(h => h.SessionId == session.SessionId && h.MessageId == message.MessageId && !h.Deleted);
            if (stored != null) { stored.Text = text; stored.Revision = revision; ScheduleHistorySave(); }
        }
        if (session.TargetPeerId != null) RefreshRoomsList();
    }

    private async Task PublishEditAsync(ChatSession session, ChatMessage message, string text)
    {
        if (!message.IsMine || message.IsSystem || message.IsFileCard || string.IsNullOrWhiteSpace(text) ||
            !session.Messages.Contains(message) || !sessions.ContainsKey(session.SessionId)) return;
        if (session.SessionId != NotesId && (AmIGloballyMuted || AmIGloballyKicked ||
            (knownRooms.TryGetValue(session.RoomId, out var room) && room.MutedUserIds.Contains(myId) && !IsPrivileged)))
        {
            AddSystemMessage(session, "Bu konuşmada düzenleme iznin yok.");
            return;
        }
        var recipients = GetTargetPeers(session);
        if (session.TargetPeerId != null && session.SessionId != NotesId && recipients.Count == 0)
        {
            AddSystemMessage(session, "Kişi çevrimdışı. Mesaj değiştirilmedi.");
            return;
        }
        long revision = Math.Max(DateTime.UtcNow.Ticks, message.Revision + 1);
        ApplyEdit(session, message, text, revision);
        if (recipients.Count == 0) return;
        var packet = new NetworkPacket { Type = "edit_message", Id = myId, Name = username, RoomId = session.RoomId,
            TargetId = session.TargetPeerId, MessageId = message.MessageId, Revision = revision, Text = text, SupportsReceipts = true };
        var results = await Task.WhenAll(recipients.Select(p => SendTcpPacketAsync(p, packet)));
        if (results.Any(ok => !ok)) AddSystemMessage(session, "Düzenleme yerelde kaydedildi. Bazı kişilerden onay alınamadı.");
    }

    private async Task DeliverTextAsync(ChatSession session, ChatMessage row, NetworkPacket packet,
        List<PeerInfo> targets, bool hadUnconfirmed = false)
    {
        row.RetryDelivery = null;
        row.Delivery = "…";
        async Task<bool> Send(PeerInfo peer)
        {
            var outgoing = packet.ForDelivery(peer.SupportsReceipts);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (attempt > 0) await Task.Delay(450);
                if (!session.Messages.Contains(row) || AmIGloballyMuted || AmIGloballyKicked ||
                    !CanReceiveSharedFile(session.RoomId, session.TargetPeerId, peer.Id) ||
                    !peers.TryGetValue(peer.Id, out var current) ||
                    (session.TargetPeerId == null && knownRooms.TryGetValue(session.RoomId, out var room) &&
                     room.MutedUserIds.Contains(myId) && !IsPrivileged)) return false;
                if (await SendTcpPacketAsync(current, outgoing)) return true;
            }
            return false;
        }
        var success = await Task.WhenAll(targets.Select(Send));
        var failed = targets.Where((p, i) => !success[i]).ToList();
        bool unconfirmed = hadUnconfirmed || targets.Where((p, i) => success[i]).Any(p => !p.SupportsReceipts);
        if (failed.Count == 0)
        {
            row.Delivery = unconfirmed ? "✓" : "✓✓";
            return;
        }
        row.RetryDelivery = () => DeliverTextAsync(session, row, packet, failed, unconfirmed);
        row.Delivery = $"{failed.Count} onay eksik · Tekrar dene";
    }

    private int activeChatSends;
    private async Task SendMessageToSession(ChatSession session)
    {
        activeChatSends++;
        try { await SendMessageCore(session); }
        finally { activeChatSends--; }
    }

    private async Task SendMessageCore(ChatSession session)
    {
        if (session.SessionId != NotesId && AmIGloballyMuted)
        {
            const string globalMuteWarning = "Susturulduğun için mesaj gönderemezsin.";
            var lastMsg = session.Messages.LastOrDefault();
            if (lastMsg == null || !lastMsg.IsSystem || lastMsg.Text != globalMuteWarning)
                AddSystemMessage(session, globalMuteWarning);
            return;
        }

        if (string.IsNullOrWhiteSpace(session.TargetPeerId) &&
            session.RoomId != GeneralRoomId &&
            knownRooms.TryGetValue(session.RoomId, out var mutedRoom) &&
            mutedRoom.MutedUserIds.Contains(myId) &&
            !IsPrivileged)
        {
            const string muteWarning = "Bu odada susturulduğun için mesaj gönderemezsin.";
            var lastMsg = session.Messages.LastOrDefault();
            if (lastMsg == null || !lastMsg.IsSystem || lastMsg.Text != muteWarning)
            {
                AddSystemMessage(session, muteWarning);
            }
            return;
        }

        string rawText = session.InputBox.Text;
        string text = DetectCode(rawText).Language != null ? rawText : rawText.Trim();
        bool hasText = !string.IsNullOrWhiteSpace(text);
        bool hasFiles = session.PendingFiles.Count > 0;
        if (!hasText && !hasFiles)
        {
            session.InputBox.Clear();
            session.InputBox.Focus();
            return;
        }

        var targets = GetTargetPeers(session);
        if (session.TargetPeerId != myId && !string.IsNullOrWhiteSpace(session.TargetPeerId) && targets.Count == 0)
        {
            AddSystemMessage(session, "Bu kullanıcı şu an çevrimdışı görünüyor.");
            return;
        }

        // Snapshot the whole send before any await. A new click/Enter or
        // files added during network I/O must not join this batch.
        ReplyReference? reply = session.PendingReply;
        // Quote snapshots can contain earlier room-only content. Do not send
        // those snapshots to peers outside the room's actual membership.
        if (reply != null && string.IsNullOrEmpty(session.TargetPeerId) && session.RoomId != GeneralRoomId)
            targets = targets.Where(p => CanReceiveSharedFile(session.RoomId, null, p.Id)).ToList();
        SetReplyTarget(session, null);
        var filesToSend = session.PendingFiles.ToList();
        string? sendBatchId = filesToSend.Count > 0 ? Guid.NewGuid().ToString("N") : null;
        if (hasFiles)
        {
            session.PendingFiles.Clear();
            session.PastedFiles.Clear();
            RefreshPendingFilesPanel(session);
        }

        // Mesaj metni varsa önce onu gönder.
        if (hasText)
        {
            string msgId = Guid.NewGuid().ToString("N");
            session.InputBox.Clear();
            // Gönderim sonrası odak kutuda kalsın; fare ile gönder butonuna tıklandıktan
            // sonra Enter ile hızlı üst üste mesaj gönderilebilsin.
            session.InputBox.Focus();
            AddMessage(session, MyDisplayName, text, isMine: true, senderId: myId,
                senderIsAdmin: isAdminAuthenticated, senderColorHex: MySpecialColorHex, messageId: msgId, sendBatchId: sendBatchId, reply: reply);

            var packet = new NetworkPacket
            {
                Type = "message",
                MessageId = msgId,
                SendBatchId = sendBatchId,
                Id = myId,
                Name = username,
                IsAdmin = isAdminAuthenticated,
                AdminColorHex = MySpecialColorHex,
                TargetId = session.TargetPeerId,
                RoomId = session.RoomId,
                Text = text,
                Reply = reply
            };

            var row = session.Messages.LastOrDefault(m => m.MessageId == msgId);
            if (row != null && targets.Count > 0)
                await DeliverTextAsync(session, row, packet, targets);
        }

        // Dosya eklerinde varsa hepsini file_offer olarak sun (hemen dosya içeriği gönderilmez).
        for (int i = 0; i < filesToSend.Count; i++)
            await SendFileOfferToSession(session, filesToSend[i], sendBatchId, i + 1, !hasText && i == 0 ? reply : null);

        session.InputBox.Focus();
    }

    // Keep file sharing scoped to the selected conversation. The recipient must
    // still be a member when requesting the bytes, not merely when offered them.
    private bool CanReceiveSharedFile(string roomId, string? targetPeerId, string peerId)
    {
        if (string.IsNullOrWhiteSpace(peerId) || peerId == myId ||
            IsUserGloballyKicked(peerId) || !peers.ContainsKey(peerId))
            return false;

        if (!string.IsNullOrWhiteSpace(targetPeerId))
            return string.Equals(targetPeerId, peerId, StringComparison.OrdinalIgnoreCase);

        if (roomId == GeneralRoomId)
            return true;

        return joinedRoomIds.Contains(roomId) &&
            knownRooms.TryGetValue(roomId, out var room) && !room.KickedUserIds.Contains(peerId) &&
            roomMemberIds.TryGetValue(roomId, out var members) && members.Contains(peerId);
    }

    private (string Path, long Size)? AuthorizedFileRequest(string messageId, string roomId, string requesterId)
    {
        lock (pendingFileOffersLock)
        {
            if (pendingFileOffers.TryGetValue(messageId, out var offer) &&
                offer.RoomId == roomId && offer.Recipients.Contains(requesterId) &&
                File.GetLastWriteTimeUtc(offer.Path).Ticks == offer.ModifiedUtc &&
                CanReceiveSharedFile(offer.RoomId, offer.TargetPeerId, requesterId))
                return (offer.Path, offer.Size);
        }
        return null;
    }

    private void ForgetPublicFileRecipient(string peerId, string? roomId = null)
    {
        lock (pendingFileOffersLock)
        {
            foreach (var offer in pendingFileOffers.Values)
                if (string.IsNullOrEmpty(offer.TargetPeerId) && (roomId == null || offer.RoomId == roomId))
                    offer.Recipients.Remove(peerId);
        }
    }

    private async Task<bool> OfferFileToPeerAsync(string messageId, PeerInfo peer, HashSet<(string RoomId, string BatchId)>? replayedBatches = null, ReplyReference? immediateReply = null, byte[]? immediateImagePreview = null)
    {
        (string Path, string RoomId, long Size, string? TargetPeerId, HashSet<string> Recipients, string? BatchId, int BatchIndex, long ModifiedUtc) offer;
        lock (pendingFileOffersLock)
        {
            if (!pendingFileOffers.TryGetValue(messageId, out offer) ||
                !CanReceiveSharedFile(offer.RoomId, offer.TargetPeerId, peer.Id))
                return false;
            // Claim the recipient before asynchronous sending so concurrent hello
            // and room-join notifications cannot send duplicate cards.
            if (!offer.Recipients.Add(peer.Id))
                return true;
        }

        bool delivered = false;
        try
        {
            var info = new FileInfo(offer.Path);
            if (!info.Exists || info.Length != offer.Size || info.LastWriteTimeUtc.Ticks != offer.ModifiedUtc)
                return false;

            // For a late joiner, replay the accompanying text only when it
            // still exists in this public conversation. Message IDs deduplicate
            // the text on clients that already received the initial send.
            if (replayedBatches != null && offer.BatchId != null &&
                !replayedBatches.Contains((offer.RoomId, offer.BatchId)))
            {
                HistoryEntry? caption;
                lock (historyLock)
                    caption = historyEntries.FirstOrDefault(h => h.IsMine && !h.IsSystem && !h.IsFileCard &&
                        h.RoomId == offer.RoomId && string.IsNullOrEmpty(h.TargetPeerId) &&
                        h.SendBatchId == offer.BatchId && !string.IsNullOrWhiteSpace(h.Text));

                if (caption != null && !await SendTcpPacketAsync(peer, new NetworkPacket
                    {
                        Type = "message",
                        MessageId = caption.MessageId,
                        SendBatchId = offer.BatchId,
                        SendBatchIndex = 0,
                        Id = myId,
                        Name = username,
                        IsAdmin = isAdminAuthenticated,
                        AdminColorHex = MySpecialColorHex,
                        RoomId = offer.RoomId,
                        Text = caption.Text,
                        Time = caption.Time,
                        SentAt = caption.SentAt,
                        Reply = caption.Reply,
                        ReactionSnapshot = caption.Reactions?.ToList()
                    }))
                    return false;
                replayedBatches.Add((offer.RoomId, offer.BatchId));
            }

            HistoryEntry? savedOffer;
            lock (historyLock)
                savedOffer = historyEntries.FirstOrDefault(h => h.MessageId == messageId && h.IsFileCard);
            byte[]? imagePreview = immediateImagePreview ?? savedOffer?.ImagePreviewBytes;
            if (imagePreview == null && replayedBatches != null && IsPreviewImageFile(offer.Path))
                imagePreview = await Task.Run(() => CreateImagePreviewBytes(offer.Path));
            delivered = await SendTcpPacketAsync(peer, new NetworkPacket
            {
                Type = "file_offer",
                IsReplay = replayedBatches != null,
                FileReceipts = peer.FileReceipts,
                Time = savedOffer?.Time,
                SentAt = savedOffer?.SentAt,
                MessageId = messageId,
                SendBatchId = offer.BatchId,
                SendBatchIndex = offer.BatchIndex,
                Id = myId,
                Name = username,
                IsAdmin = isAdminAuthenticated,
                AdminColorHex = MySpecialColorHex,
                TargetId = offer.TargetPeerId,
                RoomId = offer.RoomId,
                FileName = info.Name,
                FileSize = offer.Size,
                ImagePreviewBytes = imagePreview,
                Reply = immediateReply ?? savedOffer?.Reply,
                ReactionSnapshot = savedOffer?.Reactions?.ToList()
            });
            return delivered;
        }
        catch { return false; }
        finally
        {
            if (!delivered)
            {
                lock (pendingFileOffersLock)
                    if (pendingFileOffers.TryGetValue(messageId, out var current) &&
                        ReferenceEquals(current.Recipients, offer.Recipients))
                        current.Recipients.Remove(peer.Id);
            }
        }
    }

    private async Task ReplaySharedFileOffersAsync(PeerInfo peer, string? roomId = null)
    {
        // Private offers are never replayed to newly discovered users.
        List<string> ids;
        lock (pendingFileOffersLock)
        {
            ids = pendingFileOffers
                .Where(kv => string.IsNullOrEmpty(kv.Value.TargetPeerId) &&
                    (roomId == null || kv.Value.RoomId == roomId) &&
                    !kv.Value.Recipients.Contains(peer.Id) &&
                    CanReceiveSharedFile(kv.Value.RoomId, null, peer.Id))
                .Select(kv => kv.Key).ToList();
        }
        var replayedBatches = new HashSet<(string RoomId, string BatchId)>();
        foreach (var id in ids)
            await OfferFileToPeerAsync(id, peer, replayedBatches);
    }

    private async Task SendFileOfferToSession(ChatSession session, string filePath, string? sendBatchId = null, int sendBatchIndex = 1, ReplyReference? reply = null)
    {
        if (session.SessionId != NotesId && AmIGloballyMuted)
        {
            AddSystemMessage(session, "Susturulduğun için dosya gönderemezsin.");
            return;
        }

        bool isPrivate = !string.IsNullOrWhiteSpace(session.TargetPeerId);
        if (!isPrivate && session.RoomId != GeneralRoomId &&
            (!joinedRoomIds.Contains(session.RoomId) ||
             !knownRooms.TryGetValue(session.RoomId, out var room) ||
             room.KickedUserIds.Contains(myId) ||
             (room.MutedUserIds.Contains(myId) && !IsPrivileged)))
        {
            AddSystemMessage(session, "Bu odada dosya paylaşımına izin verilmiyor.");
            return;
        }
        var targets = peers.Values.Where(p => CanReceiveSharedFile(session.RoomId, session.TargetPeerId, p.Id)).ToList();
        if (session.TargetPeerId != myId && isPrivate && targets.Count == 0)
        {
            AddSystemMessage(session, "Seçili kullanıcı çevrimdışı görünüyor.");
            return;
        }

        FileInfo fileInfo;
        try
        {
            fileInfo = new FileInfo(filePath);
            if (!fileInfo.Exists)
            {
                AddSystemMessage(session, "Dosya bulunamadı. Yeniden seçmeyi dene.");
                return;
            }
            if (fileInfo.Length > MaxFileSizeBytes)
            {
                AddSystemMessage(session, "En fazla 5 GB boyutunda dosya gönderebilirsin.");
                return;
            }
        }
        catch (Exception ex)
        {
            AddSystemMessage(session, $"Dosya açılamadı: {ex.Message}");
            return;
        }

        byte[]? imagePreview = IsPreviewImageFile(filePath)
            ? await Task.Run(() => CreateImagePreviewBytes(filePath)) : null;
        string fileMsgId = Guid.NewGuid().ToString("N");
        if (session.TargetPeerId == myId)
        {
            var local = fileInfo;
            if (AppSettings.Current.CopyNotes)
            {
                string? destination = null;
                try
                {
                    var folder = Directory.CreateDirectory(Path.Combine(DataRoot, "Notlar", fileMsgId));
                    destination = Path.Combine(folder.FullName, fileInfo.Name);
                    await Task.Run(() => File.Copy(fileInfo.FullName, destination));
                    local = new FileInfo(destination);
                }
                catch (Exception ex)
                {
                    AddSystemMessage(session, $"Not kopyalanamadı: {ex.Message}");
                    return;
                }
            }
            AddFileCardMessage(session, local.Name, local.Length, myId, username, fileMsgId,
                isMine: true, localFilePath: local.FullName, sendBatchId: sendBatchId, sendBatchIndex: sendBatchIndex,
                reply: reply, imagePreviewBytes: imagePreview);
            return;
        }
        lock (pendingFileOffersLock)
            pendingFileOffers[fileMsgId] = (fileInfo.FullName, session.RoomId, fileInfo.Length,
                session.TargetPeerId, new HashSet<string>(StringComparer.OrdinalIgnoreCase), sendBatchId, sendBatchIndex, fileInfo.LastWriteTimeUtc.Ticks);

        // Public/room files are local chat entries even with no online recipient.
        // A direct message retains the existing requirement of a reachable recipient.
        if (!isPrivate)
            AddFileCardMessage(session, fileInfo.Name, fileInfo.Length, myId, username, fileMsgId,
                isMine: true, localFilePath: fileInfo.FullName, sendBatchId: sendBatchId, sendBatchIndex: sendBatchIndex, reply: reply, imagePreviewBytes: imagePreview);

        var offers = await Task.WhenAll(targets.Select(peer =>
            OfferFileToPeerAsync(fileMsgId, peer, immediateReply: reply, immediateImagePreview: imagePreview)));
        int delivered = offers.Count(ok => ok);

        if (isPrivate)
        {
            if (delivered == 0)
            {
                lock (pendingFileOffersLock)
                    pendingFileOffers.Remove(fileMsgId);
                AddSystemMessage(session, "Dosya paylaşımı gönderilemedi. Ağ bağlantısını kontrol edip yeniden dene.");
                return;
            }
            AddFileCardMessage(session, fileInfo.Name, fileInfo.Length, myId, username, fileMsgId,
                isMine: true, localFilePath: fileInfo.FullName, sendBatchId: sendBatchId, sendBatchIndex: sendBatchIndex, reply: reply, imagePreviewBytes: imagePreview);
        }
        else if (targets.Count > 0 && delivered < targets.Count)
        {
            AddSystemMessage(session, "Dosya sohbetine eklendi. Ulaşamayan kullanıcılar yeniden bağlandığında tekrar sunulacak.");
        }
    }

    private async Task SelectAndSendFileToSession(ChatSession session)
    {
        if (AmIGloballyMuted)
        {
            MessageBox.Show("Susturulduğun için dosya gönderemezsin.", "CHAT");
            return;
        }

        if (session.TargetPeerId != myId && !string.IsNullOrWhiteSpace(session.TargetPeerId) && GetTargetPeers(session).Count == 0)
        {
            MessageBox.Show(
                string.IsNullOrWhiteSpace(session.TargetPeerId)
                    ? "Şu anda ağda dosya gönderebileceğin başka kullanıcı görünmüyor."
                    : "Seçili kullanıcı çevrimdışı görünüyor.",
                "CHAT");
            return;
        }

        var dialog = new OpenFileDialog { Title = "Gönderilecek dosyayı veya görseli seç" };
        if (dialog.ShowDialog() != true)
            return;

        activeChatSends++;
        try { await SendFileOfferToSession(session, dialog.FileName); }
        finally { activeChatSends--; }
    }

    private async Task SendFileErrorAsync(PeerInfo requester, NetworkPacket request, string error)
    {
        await SendTcpPacketAsync(requester, new NetworkPacket
        {
            Type = "file_error",
            Id = myId,
            Name = username,
            TargetId = request.Id,
            RoomId = request.RoomId,
            MessageId = request.MessageId,
            FileRequestId = request.FileRequestId,
            Text = error
        });
    }

    private async Task StreamFileToPeerAsync(PeerInfo requester, NetworkPacket request, string filePath, long offeredSize)
    {
        bool headerSent = false;
        try
        {
            var fileInfo = new FileInfo(filePath);
            if (!fileInfo.Exists)
            {
                await SendFileErrorAsync(requester, request, "Dosya sahibi tarafından taşınmış veya silinmiş.");
                return;
            }
            await using var fs = new FileStream(fileInfo.FullName, FileMode.Open, FileAccess.Read, FileShare.Read,
                ChunkSizeBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (fs.Length != offeredSize || fs.Length > MaxFileSizeBytes)
            {
                await SendFileErrorAsync(requester, request, "Dosya boyutu değişmiş. Yeniden paylaşılması gerekiyor.");
                return;
            }

            using TcpClient client = new();
            using var transferTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await client.ConnectAsync(requester.Address, requester.ListenPort, transferTimeout.Token);
            transferTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            using NetworkStream stream = client.GetStream();

            var headerPacket = new NetworkPacket
            {
                Type = "file_chunk",
                MessageId = request.MessageId,
                FileRequestId = request.FileRequestId,
                Id = myId,
                Name = username,
                IsAdmin = isAdminAuthenticated,
                AdminColorHex = MySpecialColorHex,
                TargetId = request.Id,
                RoomId = request.RoomId,
                FileName = fileInfo.Name,
                FileSize = fs.Length
            };

            byte[] headerBytes = Encoding.UTF8.GetBytes(JsonUtil.Serialize(headerPacket) + "\n");
            await stream.WriteAsync(headerBytes, transferTimeout.Token);
            headerSent = true;
            byte[] buffer = new byte[ChunkSizeBytes];

            long remaining = offeredSize;
            while (remaining > 0)
            {
                int bytesRead = await fs.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), transferTimeout.Token);
                if (bytesRead == 0)
                    throw new IOException("Dosya aktarım sırasında değişti.");
                await stream.WriteAsync(buffer.AsMemory(0, bytesRead), transferTimeout.Token);
                remaining -= bytesRead;
                transferTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[FileSend] {ex.Message}");
            if (!headerSent)
                await SendFileErrorAsync(requester, request, "Dosya aktarımı başlatılamadı. Dosya erişimini veya ağ bağlantısını kontrol et.");
        }
    }

    // =====================================================================
    //  MESAJLAR
    // =====================================================================

    private void AddMessage(
        ChatSession? session,
        string name,
        string text,
        bool isMine,
        bool isSystem = false,
        bool playNotification = false,
        bool saveToHistory = true,
        string? customTime = null,
        string? senderId = null,
        bool senderIsAdmin = false,
        string? senderColorHex = null,
        string? messageId = null,
        string? sendBatchId = null,
        int sendBatchIndex = 0,
        ReplyReference? reply = null,
        IReadOnlyList<MessageReaction>? reactions = null, DateTime? sentAt = null, long revision = 0)
    {
        if (session == null)
            return;

        sendBatchId = !isSystem && Guid.TryParseExact(sendBatchId, "N", out var batchGuid)
            ? batchGuid.ToString("N") : null;
        var existingMessage = string.IsNullOrWhiteSpace(messageId) ? null :
            session.Messages.FirstOrDefault(m => m.MessageId == messageId);
        if (existingMessage != null)
        {
            if (reactions is { Count: > 0 })
            {
                foreach (var reaction in reactions.Take(2048))
                    if (reaction != null) ReceiveReaction(session, existingMessage.MessageId, reaction, persist: false);
                PersistReactionState(session, existingMessage);
            }
            return;
        }

        string time = customTime ?? DateTime.Now.ToString("HH:mm");
        string effectiveId = senderId ?? (isMine ? myId : "");
        string effectiveMsgId = string.IsNullOrWhiteSpace(messageId) ? Guid.NewGuid().ToString("N") : messageId!;
        string? effectiveColor = senderIsAdmin && effectiveId == myId ? adminNameColorHex : senderColorHex;

        var badge = isSystem ? null : GetBadge(effectiveId, senderIsAdmin, effectiveColor);
        var code = isSystem ? (Language: (string?)null, Text: "") : DetectCode(text);
        var msg = new ChatMessage
        {
            MessageId = effectiveMsgId,
            Revision = revision,
            SendBatchId = sendBatchId,
            SendBatchIndex = 0,
            Reply = isSystem ? null : NormalizeReply(reply),
            CodeLanguage = code.Language,
            CodeText = code.Text,
            SenderId = effectiveId,
            IsMine = isMine,
            IsSystem = isSystem,
            Name = senderIsAdmin && !isSystem && name.EndsWith(" [Yönetici]", StringComparison.OrdinalIgnoreCase)
                ? name[..^" [Yönetici]".Length] : name,
            Text = text,
            Time = time,
            SentAt = sentAt ?? (customTime == null ? DateTime.Now : null),
            BubbleAlignment = isSystem
                ? HorizontalAlignment.Center
                : isMine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            // Tüm balonlar mevcut temanın ChatTheme.CardBg'ini kullanır;
            // SyncSessionAvatars'da aynı renk uygulandığından tema geçişinde
            // veya yeni mesaj eklendiğinde eski açık/koyu renkte kalma yok.
            BubbleBrush = ChatTheme.CardBg,
            TextBrush = ChatTheme.Text,
            NameBrush = GetUserDisplayBrush(effectiveId, isMine, isSystem, effectiveColor),
            BorderBrush = badge != null && !senderIsAdmin && !isMine ? BrushFromHex("#8A6D1F") : Brushes.Transparent,
            BorderThickness = badge != null && !senderIsAdmin && !isMine ? new Thickness(1) : new Thickness(0),
            BadgeText = badge?.Text,
            BadgeForeground = badge?.Fore ?? Brushes.White,
            BadgeBackground = badge?.Back ?? Brushes.Transparent,
            BadgeVisibility = badge != null ? Visibility.Visible : Visibility.Collapsed
        };
        InitializeReactions(session, msg, reactions);
        session.Messages.Add(msg);


        session.OnChatAppend?.Invoke(msg, playNotification || (isMine && saveToHistory));

        if (saveToHistory)
            SaveHistoryEntry(session, effectiveMsgId, name, text, time, isMine, isSystem, senderIsAdmin, effectiveColor, senderId: effectiveId, sendBatchId: sendBatchId, sendBatchIndex: 0, reply: msg.Reply, reactions: msg.Reactions, sentAt: msg.SentAt, revision: revision);

        if (playNotification) RecordIncoming(session, msg);
    }

    private void RecordIncoming(ChatSession session, ChatMessage message)
    {
        if (message.IsMine || message.IsSystem || restoringHistory) return;
        if (message.SendBatchId != null && session.Messages.Any(m => m != message &&
            m.SenderId == message.SenderId && m.SendBatchId == message.SendBatchId)) return;
        if (AppSettings.Current.HiddenChats.Remove(session.SessionId)) AppSettings.Save();
        if (!AppSettings.Current.MutedChats.Contains(session.SessionId)) NotifyIncomingMessage();
        if (ChatTabs.SelectedItem != session.Tab)
        {
            session.UnreadCount++;
            UpdateUnreadBadge(session);
        }
        RefreshRoomsList();
    }

    private string GetLocalReactionKey()
    {
        if (localReactionKey != null) return localReactionKey;
        if (!Guid.TryParse(AppSettings.Current.ReactionIdentity, out var identity))
        {
            // Another local instance may already have initialized this optional setting.
            try
            {
                if (File.Exists(AppSettings.FilePath))
                {
                    var saved = JsonUtil.Deserialize<AppSettings.Data>(File.ReadAllText(AppSettings.FilePath));
                    Guid.TryParse(saved?.ReactionIdentity, out identity);
                }
            }
            catch { }
            if (identity == Guid.Empty) identity = Guid.NewGuid();
            AppSettings.Current.ReactionIdentity = identity.ToString("N");
            AppSettings.Save();
        }
        return localReactionKey = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(identity.ToString("N") + ":" + username.ToUpperInvariant())));
    }

    private static ReplyReference? NormalizeReply(ReplyReference? reply)
    {
        if (reply == null || string.IsNullOrWhiteSpace(reply.MessageId) || reply.MessageId.Length > 128) return null;
        return new ReplyReference(reply.MessageId, LimitPreview(reply.Name, 80), LimitPreview(reply.Preview, 180));
    }

    private static bool ValidReaction(MessageReaction reaction) =>
        reaction != null && reaction.UserId is { Length: 64 } && reaction.UserId.All(Uri.IsHexDigit) &&
        reaction.Version > 0 && reaction.Version <= DateTime.MaxValue.Ticks &&
        QuickEmojis.Contains(reaction.Emoji) && reaction.Name != null;

    private static bool MergeReaction(List<MessageReaction> states, MessageReaction reaction)
    {
        if (!ValidReaction(reaction)) return false;
        reaction = reaction with { UserId = reaction.UserId.ToUpperInvariant(), Name = LimitPreview(reaction.Name, 80) };
        int index = states.FindIndex(r => r.UserId == reaction.UserId && r.Emoji == reaction.Emoji);
        if (index >= 0)
        {
            if (states[index].Version >= reaction.Version) return false;
            states[index] = reaction;
        }
        else
        {
            if (states.Count >= 2048) return false;
            states.Add(reaction);
        }
        return true;
    }

    private void InitializeReactions(ChatSession session, ChatMessage message, IReadOnlyList<MessageReaction>? snapshot)
    {
        if (message.IsSystem) return;
        var states = new List<MessageReaction>();
        if (snapshot != null)
            foreach (var reaction in snapshot.Take(2048))
                if (reaction != null) MergeReaction(states, reaction);
        if (earlyReactions.Remove((session.SessionId, message.MessageId), out var pending))
            foreach (var reaction in pending) MergeReaction(states, reaction);
        message.Reactions = states;
    }

    private void ReceiveReaction(ChatSession session, string messageId, MessageReaction reaction, bool persist = true)
    {
        if (!ValidReaction(reaction) || messageId.Length > 128) return;
        var message = session.Messages.FirstOrDefault(m => m.MessageId == messageId);
        if (message == null)
        {
            var key = (session.SessionId, messageId);
            if (!earlyReactions.TryGetValue(key, out var pending))
            {
                if (earlyReactions.Count >= 128) earlyReactions.Remove(earlyReactions.Keys.First());
                earlyReactions[key] = pending = new List<MessageReaction>();
            }
            if (pending.Count < 128) MergeReaction(pending, reaction);
            return;
        }
        if (message.IsSystem) return;
        var states = message.Reactions.ToList();
        if (!MergeReaction(states, reaction)) return;
        message.Reactions = states;
        if (persist) PersistReactionState(session, message);
    }

    private void PersistReactionState(ChatSession session, ChatMessage message)
    {
        lock (historyLock)
        {
            var entry = historyEntries.FirstOrDefault(h => h.SessionId == session.SessionId && h.MessageId == message.MessageId);
            if (entry == null) return;
            entry.Reactions = message.Reactions.ToList();
            ScheduleHistorySave();
        }
    }

    private async Task ToggleReactionAsync(ChatSession session, ChatMessage message, string emoji)
    {
        if (message.IsSystem || !session.Messages.Contains(message) || !QuickEmojis.Contains(emoji) ||
            AmIGloballyMuted) return;
        bool direct = !string.IsNullOrEmpty(session.TargetPeerId);
        if (!direct && session.RoomId != GeneralRoomId &&
            (!joinedRoomIds.Contains(session.RoomId) || !knownRooms.TryGetValue(session.RoomId, out var room) ||
             room.KickedUserIds.Contains(myId) || (room.MutedUserIds.Contains(myId) && !IsPrivileged)))
            return;
        var targets = peers.Values.Where(p => CanReceiveSharedFile(session.RoomId, session.TargetPeerId, p.Id)).ToList();
        if (session.TargetPeerId != myId && direct && targets.Count == 0)
        {
            AddSystemMessage(session, "Kullanıcı çevrimdışı; tepki gönderilemedi.");
            return;
        }
        string key = GetLocalReactionKey();
        var previous = message.Reactions.FirstOrDefault(r => r.UserId == key && r.Emoji == emoji);
        long version = Math.Max(DateTime.UtcNow.Ticks, (previous?.Version ?? 0) + 1);
        if (version > DateTime.MaxValue.Ticks) return;
        var reaction = new MessageReaction(key, username, emoji, previous?.Added != true, version);
        ReceiveReaction(session, message.MessageId, reaction);
        if (session.TargetPeerId == myId) return;
        var packet = new NetworkPacket
        {
            Type = "reaction", MessageId = message.MessageId, Id = myId, Name = username,
            IsAdmin = isAdminAuthenticated, RoomId = session.RoomId, TargetId = session.TargetPeerId,
            Reaction = reaction
        };
        var delivered = await Task.WhenAll(targets.Select(p => SendTcpPacketAsync(p, packet)));
        if (delivered.Any(ok => !ok))
            AddSystemMessage(session, "Tepki bazı kullanıcılara ulaşmadı; ağ bağlantısını kontrol et.");
    }

    private static void ScrollMessagesToBottom(ListBox messagesList)
    {
        if (messagesList == null || messagesList.Items.Count == 0)
            return;

        // ItemsSource.itemsSource üzerindeki son öğenin kapsayıcısına (ListBoxItem) zıplayıp
        // içindeki ScrollViewer'ı alt olarak kaydır; virtualization açıkken ScrollIntoView
        // tek başına son mesajın tam görünür kalmasını garantilemez.
        messagesList.ScrollIntoView(messagesList.Items[^1]);
        ListBoxItem? lastItem = null;
        if (messagesList.ItemContainerGenerator.ContainerFromIndex(messagesList.Items.Count - 1) is ListBoxItem li)
            lastItem = li;
        else
        {
            messagesList.UpdateLayout();
            if (messagesList.ItemContainerGenerator.ContainerFromIndex(messagesList.Items.Count - 1) is ListBoxItem liRetry)
                lastItem = liRetry;
        }

        if (lastItem != null)
            lastItem.BringIntoView();

        var scrollViewer = FindDescendant<ScrollViewer>(messagesList);
        if (scrollViewer != null)
            scrollViewer.ScrollToBottom();
    }

    private static T? FindDescendant<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root == null)
            return null;

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child == null)
                continue;

            if (child is T typed)
                return typed;

            var found = FindDescendant<T>(child);
            if (found != null)
                return found;
        }

        return null;
    }

    private void UpdateUnreadBadge(ChatSession session)
    {
        if (session.TargetPeerId != null) UpdateDirectUnread();
        if (session.UnreadBadge == null || session.UnreadBadgeTextBlock == null)
            return;

        if (session.UnreadCount > 0)
        {
            session.UnreadBadgeTextBlock.Text = session.UnreadBadgeText;
            session.UnreadBadge.Visibility = Visibility.Visible;
        }
        else
        {
            session.UnreadBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void AddSystemMessage(ChatSession? session, string text)
    {
        // Aynı durum mesajının ardışık olarak tekrar eklenmesini engelle (ağ
        // paketi tekrarı veya kopma/yeniden bağlanma anında gereksiz kopyalama olmasın).
        if (session != null && session.Messages.Count > 0)
        {
            var son = session.Messages[^1];
            if (son.IsSystem && string.Equals(son.Text, text, StringComparison.Ordinal))
                return;
        }

        AddMessage(session, "SİSTEM", text, isMine: false, isSystem: true, saveToHistory: false);
    }

    private bool CanDeleteMessage(ChatSession session, ChatMessage msg)
    {
        if (msg.IsSystem)
            return false;

        if (msg.IsMine || msg.SenderId == myId)
            return true;

        if (CanDo(AdminPerms.Delete))
            return true;

        return string.IsNullOrWhiteSpace(session.TargetPeerId) &&
               knownRooms.TryGetValue(session.RoomId, out var room) &&
               room.OwnerId == myId;
    }

    private async Task DeleteMessageInSessionAsync(ChatSession session, ChatMessage msg)
    {
        if (string.IsNullOrWhiteSpace(msg.MessageId) || !CanDeleteMessage(session, msg))
            return;

        RemoveMessageById(session.SessionId, msg.MessageId, persistHistory: true);

        var deletePacket = new NetworkPacket
        {
            Type = "delete_message",
            Id = myId,
            Name = username,
            IsAdmin = isAdminAuthenticated,
            AdminColorHex = MySpecialColorHex,
            TargetId = session.TargetPeerId,
            RoomId = session.RoomId,
            MessageId = msg.MessageId
        };

        foreach (var peer in GetTargetPeers(session))
            await SendTcpPacketAsync(peer, deletePacket);
    }

    private void RemoveMessageById(string sessionId, string messageId, bool persistHistory)
    {
        if (string.IsNullOrWhiteSpace(messageId))
            return;

        bool removedAny = false;
        ChatMessage? removed = null;
        ChatSession? removalSession = null;
        object? selectedBefore = null;
        int selectedIdx = -1;

        // ObservableCollection ve ListBox seçimi UI thread'de değiştirilmeli;
        // ağ akışından gelen delete_message bu metodu arka plan iş parçacığında
        // çağırabilir (UI thread'inde hata veya seçim bozulması olmasın).
        Dispatcher.Invoke(() =>
        {
            removedAny = false;

            if (!string.IsNullOrWhiteSpace(sessionId) && sessions.TryGetValue(sessionId, out var target))
            {
                removalSession = target;
                var list = target.MessagesList;
                if (list != null)
                {
                    selectedBefore = list.SelectedItem;
                    selectedIdx = list.Items.IndexOf(selectedBefore);
                }
                removed = target.Messages.FirstOrDefault(m => m.MessageId == messageId);
                if (removed != null)
                {
                    target.Messages.Remove(removed);
                    removedAny = true;
                }
            }



            // Silinen mesaj ListBox'ta seçiliyse seçim bozulmasın: aynı indeksteki
            // sonraki öğe seçilsin; liste boşsa veya indeks geçersizse temizle.
            if (removalSession != null && removalSession.MessagesList != null &&
                ReferenceEquals(selectedBefore, removed))
            {
                var list = removalSession.MessagesList;
                if (list.Items.Count == 0)
                    list.SelectedItem = null;
                else if (selectedIdx >= 0 && selectedIdx < list.Items.Count)
                    list.SelectedItem = list.Items[selectedIdx];
                else
                    list.SelectedItem = null;
            }
        });

        if (!removedAny)
            return;

        if (removed is { IsMine: true, IsFileCard: true })
        {
            lock (pendingFileOffersLock)
                pendingFileOffers.Remove(messageId);
        }

        if (!persistHistory)
            return;

        try
        {
            lock (historyLock)
            {
                int index = historyEntries.FindIndex(h => h.MessageId == messageId && h.SessionId == sessionId);
                if (index >= 0)
                    historyEntries[index] = new HistoryEntry { MessageId = messageId, SessionId = sessionId,
                        RoomId = historyEntries[index].RoomId, TargetPeerId = historyEntries[index].TargetPeerId, Deleted = true };
                ScheduleHistorySave();
            }
        }
        catch
        {
        }
    }

    private void NotifyIncomingMessage()
    {
        // Bildirimler kapalıysa veya pencere aktifse gereksiz uyarı tetikleme.
        if (!notificationsEnabled || IsActive)
            return;

        try { if (AppSettings.Current.NotificationSound) System.Media.SystemSounds.Asterisk.Play(); }
        catch { }

        // Pencere tepside gizliyken veya etkin değilse tepsi ikonundan kısa bir
        // bildirim balonu göster.
        if (WindowState == WindowState.Minimized || !IsVisible)
            ShowTrayBalloon("CHAT", "Yeni mesaj var", 1500);

        try
        {
            var helper = new System.Windows.Interop.WindowInteropHelper(this);
            if (helper.Handle == IntPtr.Zero)
                return;

            var fw = new FLASHWINFO
            {
                cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<FLASHWINFO>(),
                hwnd = helper.Handle,
                dwFlags = FLASHW_ALL | FLASHW_TIMERNOFG,
                uCount = 5,
                dwTimeout = 0
            };
            FlashWindowEx(ref fw);
        }
        catch
        {
        }
    }

    // =====================================================================
    //  GEÇMİŞ
    // =====================================================================

    // Keep only a local cutoff, never send it as a chat entry.
    private const string ClearMarker = "local_history_cutoff";
    private DateTime? historyCutoffUtc;
    private bool PredatesLocalClear(DateTime? sent) =>
        historyCutoffUtc is DateTime cutoff && (!sent.HasValue || sent.Value.ToUniversalTime() <= cutoff);

    private string ClearLocalHistory(bool includeNotes)
    {
        if (historyWriteBlocked || restoringHistory) return "Geçmişe erişilemiyor. Kayıtlar değiştirilmedi.";
        if (activeChatSends != 0 || sessions.Values.Any(s => s.DownloadCancellation != null || s.DownloadReceiving))
            return "Dosya aktarımı veya gönderim tamamlanınca tekrar dene.";

        var cutoff = DateTime.UtcNow;
        lock (historyLock)
        {
            var previous = historyEntries.ToArray();
            historyEntries.RemoveAll(h => includeNotes || h.SessionId != NotesId);
            historyEntries.Add(new HistoryEntry { Deleted = true, SessionId = ClearMarker, RoomId = "", SentAt = cutoff });
            try { WriteChatHistory(); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                historyEntries.Clear();
                historyEntries.AddRange(previous);
                return "Geçmiş temizlenemedi. Önceki kayıtlar korundu.";
            }
            historySaveTimer.Stop();
            historyLoaded = true;
            historyCutoffUtc = cutoff;
        }

        lock (pendingFileOffersLock) pendingFileOffers.Clear();
        earlyReactions.Clear();
        HideMessageCopyPopup();
        foreach (var chat in sessions.Values.ToArray())
        {
            if (!includeNotes && chat.SessionId == NotesId) continue;
            SetReplyTarget(chat, null);
            chat.Messages.Clear();
            chat.LastActivity = 0;
            chat.UnreadCount = 0;
            UpdateUnreadBadge(chat);
        }
        RefreshRoomsList();
        return includeNotes ? "Geçmiş ve notlar temizlendi." : "Geçmiş temizlendi. Kendime Notlar korundu.";
    }

    private void LoadTemporaryHistory()
    {
        try
        {
            if (!File.Exists(HistoryFilePath))
                return;

            string json = ReadChatHistory();
            var loaded = JsonUtil.Deserialize<List<HistoryEntry>>(json);
            if (loaded == null) throw new InvalidDataException("Geçmiş biçimi geçersiz.");
            if (loaded.Count == 0) { historyLoaded = true; return; }

            lock (historyLock)
            {
                historyEntries.Clear();
                historyEntries.AddRange(loaded);
                historyCutoffUtc = loaded.FirstOrDefault(h => h.Deleted && h.SessionId == ClearMarker)?.SentAt?.ToUniversalTime();
                historyLoaded = true;
            }

            RestoreEntries(loaded.Where(e => string.IsNullOrEmpty(e.RoomId) || e.RoomId == GeneralRoomId));
            if (generalSession != null) ChatTabs.SelectedItem = generalSession.Tab;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            AddSystemMessage(generalSession, "Geçmiş okunamadı. Mevcut kayıt korunacak.");
            historyWriteBlocked = true;
        }
    }

    private const string HistoryEnvelope = "CHAT-DPAPI-1:";
    private static string ReadChatHistory()
    {
        string content = File.ReadAllText(HistoryFilePath, Encoding.UTF8);
        if (!content.StartsWith(HistoryEnvelope, StringComparison.Ordinal)) return content;
        var data = System.Security.Cryptography.ProtectedData.Unprotect(Convert.FromBase64String(content[HistoryEnvelope.Length..]),
            null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
        AppSettings.Current.ProtectHistory = true;
        return Encoding.UTF8.GetString(data);
    }
    private void WriteChatHistory()
    {
        if (historyWriteBlocked) throw new IOException("Geçmiş kilitli.");
        string content = JsonUtil.Serialize(historyEntries);
        if (AppSettings.Current.ProtectHistory)
            content = HistoryEnvelope + Convert.ToBase64String(System.Security.Cryptography.ProtectedData.Protect(
                Encoding.UTF8.GetBytes(content), null, System.Security.Cryptography.DataProtectionScope.CurrentUser));
        AppSettings.WriteAtomic(HistoryFilePath, content);
    }

    private bool restoringHistory, historyWriteBlocked;
    private readonly System.Windows.Threading.DispatcherTimer historySaveTimer = new();
    private void ScheduleHistorySave()
    {
        if (historyWriteBlocked || historySaveTimer.IsEnabled) return;
        historySaveTimer.Interval = TimeSpan.FromMilliseconds(350);
        historySaveTimer.Tick -= SaveTick;
        historySaveTimer.Tick += SaveTick;
        historySaveTimer.Start();
    }
    private void SaveTick(object? sender, EventArgs args) => FlushHistory();
    private void FlushHistory()
    {
        if (!historySaveTimer.IsEnabled) return;
        historySaveTimer.Stop();
        try
        {
            lock (historyLock) WriteChatHistory();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            AddSystemMessage(generalSession, "Geçmiş kaydedilemedi. Disk alanını kontrol et.");
        }
    }
    private void RestoreEntries(IEnumerable<HistoryEntry> entries)
    {
        restoringHistory = true;
        var changed = new HashSet<ChatSession>();
        try
        {
            foreach (var entry in entries)
            {
                if (entry.Deleted) continue;
                ChatSession? targetSession;
                if (entry.SessionId == NotesId)
                    targetSession = OpenNotes(select: false);
                else if (string.IsNullOrWhiteSpace(entry.SessionId) || entry.SessionId == GeneralRoomId)
                {
                    targetSession = generalSession;
                }
                else
                {
                    string rId = string.IsNullOrWhiteSpace(entry.RoomId) ? GeneralRoomId : entry.RoomId;
                    if (rId != GeneralRoomId && !joinedRoomIds.Contains(rId)) continue;
                    targetSession = CreateSessionTab(
                        sessionId: entry.SessionId,
                        roomId: rId,
                        title: string.IsNullOrWhiteSpace(entry.SessionTitle) ? $"💬 {entry.Name}" : entry.SessionTitle,
                        subtitle: "Geçmişten yüklendi",
                        targetPeerId: entry.TargetPeerId,
                        closable: true, select: false);
                }
                if (targetSession == null) continue;
                changed.Add(targetSession);

                string effectiveMsgId = string.IsNullOrWhiteSpace(entry.MessageId)
                    ? Guid.NewGuid().ToString("N")
                    : entry.MessageId;

                // Dosya kartı geçmiş kaydıysa boş balona dönüşmemesi için AddFileCardMessage ile geri yükle.
                if (entry.IsFileCard)
                {
                    bool localOwner = entry.IsMine && (entry.SessionId == NotesId ||
                        string.Equals(entry.Name, username, StringComparison.OrdinalIgnoreCase));
                    if (entry.SessionId == NotesId) entry.FileSenderId = myId;
                    if (localOwner && entry.RoomId == GeneralRoomId && string.IsNullOrWhiteSpace(entry.TargetPeerId) &&
                        TryRestorePublicFileOffer(entry, effectiveMsgId))
                    {
                        entry.FileSenderId = myId;
                        entry.SenderId = myId;
                    }
                    AddFileCardMessage(targetSession, entry.FileName ?? "", entry.FileSize,
                        entry.FileSenderId ?? "", entry.Name ?? "", effectiveMsgId,
                        isMine: entry.IsMine, saveToHistory: false, sentAt: entry.SentAt, customTime: entry.Time,
                        localFilePath: localOwner ? entry.LocalFilePath : null, sendBatchId: entry.SendBatchId, sendBatchIndex: entry.SendBatchIndex, batchSenderId: entry.IsMine ? myId : entry.SenderId, reply: entry.Reply, reactions: entry.Reactions, imagePreviewBytes: entry.ImagePreviewBytes);
                    if (!localOwner && entry.DownloadedPath is { } path && File.Exists(path) &&
                        targetSession.Messages.FirstOrDefault(m => m.MessageId == effectiveMsgId) is { } downloaded)
                    {
                        downloaded.DownloadedPath = path;
                        downloaded.IsDownloaded = true;
                    }
                    continue;
                }

                AddMessage(targetSession, entry.Name ?? "", entry.Text ?? "",
                    isMine: entry.IsMine, isSystem: entry.IsSystem, playNotification: false,
                    saveToHistory: false, revision: entry.Revision, sentAt: entry.SentAt, customTime: entry.Time,
                    senderId: entry.IsMine ? myId : entry.SenderId,
                    senderIsAdmin: entry.SenderIsAdmin, senderColorHex: entry.SenderColorHex,
                    messageId: effectiveMsgId, sendBatchId: entry.SendBatchId, sendBatchIndex: entry.SendBatchIndex, reply: entry.Reply, reactions: entry.Reactions);
            }

        }
        finally
        {
            restoringHistory = false;
            foreach (var session in changed)
            {
                SyncSessionAvatars(session);
                RecomputeMessageGroups(session);
            }
            RefreshRoomsList();
        }
    }

    private bool TryRestorePublicFileOffer(HistoryEntry entry, string messageId)
    {
        if (string.IsNullOrWhiteSpace(entry.LocalFilePath))
            return false;
        try
        {
            var file = new FileInfo(entry.LocalFilePath);
            if (!file.Exists || file.Length != entry.FileSize || file.Length > MaxFileSizeBytes ||
                file.LastWriteTimeUtc.Ticks != entry.ModifiedUtc ||
                !string.Equals(file.Name, entry.FileName, StringComparison.OrdinalIgnoreCase))
                return false;
            lock (pendingFileOffersLock)
                pendingFileOffers[messageId] = (file.FullName, GeneralRoomId, entry.FileSize, null,
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase), entry.SendBatchId, entry.SendBatchIndex, entry.ModifiedUtc);
            return true;
        }
        catch { return false; }
    }

    // Keep the JSON history lightweight even during long image-heavy chats.
    // Older previews can be restored from a new file offer, not the file bytes.
    private void TrimImagePreviewHistory()
    {
        const int budget = 4 * 1024 * 1024;
        int total = 0;
        for (int i = historyEntries.Count - 1; i >= 0; i--)
        {
            var entry = historyEntries[i];
            if (entry.ImagePreviewBytes is not { } bytes) continue;
            if (bytes.Length > ImagePreviewMaxBytes || total + bytes.Length > budget)
                entry.ImagePreviewBytes = null;
            else
                total += bytes.Length;
        }
    }

    private void SaveHistoryEntry(ChatSession session, string messageId, string name, string text,
        string time, bool isMine, bool isSystem, bool isAdmin, string? colorHex,
        bool isFileCard = false, string? fileName = null, long fileSize = 0, string? fileSenderId = null, string? localFilePath = null, string? senderId = null, string? sendBatchId = null, int sendBatchIndex = 0, ReplyReference? reply = null, IReadOnlyList<MessageReaction>? reactions = null, byte[]? imagePreviewBytes = null, DateTime? sentAt = null, long revision = 0)
    {
        try
        {
            lock (historyLock)
            {
                if (!historyLoaded)
                {
                    historyLoaded = true;
                    try
                    {
                        if (File.Exists(HistoryFilePath))
                        {
                        string existingJson = ReadChatHistory();
                            var existing = JsonUtil.Deserialize<List<HistoryEntry>>(existingJson);
                            if (existing == null) throw new InvalidDataException();
                            if (existing.Count > 0) historyEntries.InsertRange(0, existing);
                        }
                    }
                    catch
                    {
                        historyWriteBlocked = true;
                        AddSystemMessage(generalSession, "Geçmiş okunamadı. Mevcut kayıt korunacak.");
                    }
                }

                historyEntries.Add(new HistoryEntry
                {
                    MessageId = messageId,
                    SendBatchId = sendBatchId,
                    SendBatchIndex = sendBatchIndex,
                    SenderId = senderId ?? fileSenderId ?? (isMine ? myId : ""),
                    SessionId = session.SessionId,
                    RoomId = session.RoomId,
                    SessionTitle = session.Title,
                    TargetPeerId = session.TargetPeerId,
                    Name = name,
                    Text = text,
                    Time = time,
                    IsMine = isMine,
                    IsSystem = isSystem,
                    SenderIsAdmin = isAdmin,
                    SenderColorHex = colorHex,
                    IsFileCard = isFileCard,
                    FileName = fileName,
                    FileSize = fileSize,
                    FileSenderId = fileSenderId,
                    LocalFilePath = isMine && isFileCard ? localFilePath : null,
                    ModifiedUtc = isMine && isFileCard && localFilePath != null ? File.GetLastWriteTimeUtc(localFilePath).Ticks : 0,
                    SentAt = sentAt,
                    Revision = revision,
                    ImagePreviewBytes = isFileCard ? imagePreviewBytes : null,
                    Reply = reply,
                    Reactions = reactions is { Count: > 0 } ? reactions.ToList() : null
                });

                int excess = historyEntries.Count(h => h.SessionId == session.SessionId) - 1000;
                if (excess > 0) historyEntries.RemoveAll(h => h.SessionId == session.SessionId && excess-- > 0);
                TrimImagePreviewHistory();
                ScheduleHistorySave();
            }
        }
        catch (Exception ex)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(DataRoot, "hata_log.txt"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} SaveHistoryEntry: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}");
            }
            catch { }
        }
    }
}
