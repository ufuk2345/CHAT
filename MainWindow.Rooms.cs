using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace AtolyeChat;

public partial class MainWindow
{
    private readonly Dictionary<string, HashSet<string>> roomMemberIds = new();

    private HashSet<string> GetOrCreateRoomMembers(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
            return [];

        if (!roomMemberIds.TryGetValue(roomId, out var set))
        {
            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            roomMemberIds[roomId] = set;
        }
        return set;
    }

    private async Task CloseOwnedRoomsOnExitAsync()
    {
        var ownedRooms = knownRooms.Values
            .Where(r => r != null &&
                       !string.IsNullOrWhiteSpace(r.RoomId) &&
                       r.RoomId != GeneralRoomId &&
                       string.Equals(r.OwnerId, myId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (ownedRooms.Count == 0)
            return;

        foreach (var room in ownedRooms)
        {
            StopScreenShareCapture(room.RoomId);
            roomScreenSharers.Remove(room.RoomId);

            var closePacket = new NetworkPacket
            {
                Type = "room_close",
                Id = myId,
                Name = username,
                IsAdmin = isAdminAuthenticated,
                AdminColorHex = MySpecialColorHex,
                RoomId = room.RoomId,
                Text = room.Name
            };

            foreach (var peer in peers.Values.ToList())
                await SendTcpPacketAsync(peer, closePacket);

            if (udp != null)
            {
                try
                {
                    byte[] data = Encoding.UTF8.GetBytes(JsonUtil.Serialize(closePacket));
                    await udp.SendAsync(data, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
                }
                catch
                {
                }
            }

            knownRooms.Remove(room.RoomId);
            joinedRoomIds.Remove(room.RoomId);
            expandedRoomIds.Remove(room.RoomId);
            roomMemberIds.Remove(room.RoomId);

            if (sessions.TryGetValue(room.RoomId, out var roomSession))
            {
                CloseScreenShareViewer(roomSession);
                sessions.Remove(room.RoomId);
                ChatTabs.Items.Remove(roomSession.Tab);
            }
        }
    }

    public async Task NotifyJoinedRoomAsync(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId) || roomId == GeneralRoomId)
            return;

        joinedRoomIds.Add(roomId);
        GetOrCreateRoomMembers(roomId).Add(myId);

        RefreshRoomsList();
        RefreshAllRoomMemberLists();

        var joinPacket = new NetworkPacket
        {
            Type = "room_join",
            Id = myId,
            Name = username,
            IsAdmin = isAdminAuthenticated,
            AdminColorHex = MySpecialColorHex,
            RoomId = roomId
        };

        await Task.WhenAll(peers.Values.ToArray().Select(peer => SendTcpPacketAsync(peer, joinPacket)));
    }

    public async Task LeaveRoomAsync(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId) || roomId == GeneralRoomId)
            return;

        if (roomScreenSharers.TryGetValue(roomId, out var sharers) && sharers.Remove(myId))
        {
            StopScreenShareCapture(roomId);
            _ = BroadcastScreenShareStateAsync(roomId, false);
        }

        joinedRoomIds.Remove(roomId);
        if (roomMemberIds.TryGetValue(roomId, out var members))
            members.Remove(myId);

        if (sessions.TryGetValue(roomId, out var session))
        {
            CloseScreenShareViewer(session);
            sessions.Remove(roomId);
            ChatTabs.Items.Remove(session.Tab);
        }

        if (generalSession != null)
            ChatTabs.SelectedItem = generalSession.Tab;

        RefreshRoomsList();
        RefreshAllRoomMemberLists();

        var leavePacket = new NetworkPacket
        {
            Type = "room_leave",
            Id = myId,
            Name = username,
            IsAdmin = isAdminAuthenticated,
            AdminColorHex = MySpecialColorHex,
            RoomId = roomId
        };

        foreach (var peer in peers.Values.ToList())
            await SendTcpPacketAsync(peer, leavePacket);
    }

    private List<(string UserId, string DisplayName, bool IsOnline)> GetRoomMemberEntries(string roomId)
    {
        var result = new List<(string UserId, string DisplayName, bool IsOnline)>();
        if (string.IsNullOrWhiteSpace(roomId))
            return result;

        var now = DateTime.Now;

        if (roomId == GeneralRoomId)
        {
            result.Add((myId, MyDisplayName, true));
            foreach (var p in peers.Values
                .Where(x => now - x.LastSeen <= TimeSpan.FromSeconds(12))
                .OrderBy(x => x.Name))
            {
                result.Add((p.Id, FormatDisplayName(p.Name, p.IsAdmin), true));
            }
            return result;
        }

        knownRooms.TryGetValue(roomId, out var room);
        var activeMembers = GetOrCreateRoomMembers(roomId);

        if (joinedRoomIds.Contains(roomId) || activeMembers.Contains(myId))
            result.Add((myId, MyDisplayName, true));

        foreach (var peerId in activeMembers)
        {
            if (string.IsNullOrWhiteSpace(peerId) || peerId == myId)
                continue;

            if (room != null && room.KickedUserIds.Contains(peerId))
                continue;

            if (peers.TryGetValue(peerId, out var peer) &&
                now - peer.LastSeen <= TimeSpan.FromSeconds(12))
            {
                result.Add((peer.Id, FormatDisplayName(peer.Name, peer.IsAdmin), true));
            }
        }

        return result;
    }
}