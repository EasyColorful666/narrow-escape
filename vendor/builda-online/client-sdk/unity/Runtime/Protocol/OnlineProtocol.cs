namespace Cysj.Online
{
    /// <summary>Defines the public wire protocol that all three clients must keep in sync.</summary>
    public static class OnlineProtocol
    {
        public const int ClientProtocolVersion = 1;
        public const string ControlUpstreamErrorCode = "2002";
        public const string ClientServerVersionUnsupportedErrorCode = "2003";
        public const string RoomBandwidthLimitExceededErrorCode = "ROOM_BANDWIDTH_LIMIT_EXCEEDED";
        public const string ControlReliable = "control_reliable";
        public const string GameReliable = "game_reliable";
        public const string StateUnreliable = "state_unreliable";
        public const int ControlReliableId = 1;
        public const int GameReliableId = 2;
        public const int StateUnreliableId = 3;
        public const string TransportPing = "__cysj_transport_ping";
        public const string TransportPong = "__cysj_transport_pong";
        public const string TransportLeave = "__cysj_room_leave";
        public const string TransportLeft = "__cysj_room_left";
        public const string MatchConnectionPending = "match_connection_pending";
    }

    /// <summary>Centralizes the Gateway control message types.</summary>
    internal static class ControlMessages
    {
        public const string Auth = "auth";
        public const string MatchJoinRoom = "match_join_room_v2";
        public const string MatchJoinPool = "match_join_pool_v2";
        public const string MatchJoinRankPool = "match_join_rank_pool_v2";
        public const string NetworkClustersGet = "network_clusters_get";
        public const string NetworkQualityReport = "network_quality_report_v1";
        public const string RoomSwitchState = "room_switch_state";
        public const string RoomSwitchCurrent = "room_switch_current";
        public const string MatchTicketGet = "match_ticket_get";
        public const string MatchTicketHeartbeat = "match_ticket_heartbeat";
        public const string MatchTicketCancel = "match_ticket_cancel";
        public const string MatchTicketUpdated = "match_ticket_updated";
        public const string PartyCreate = "party_create";
        public const string PartyCurrent = "party_current";
        public const string PartyGet = "party_get";
        public const string PartyJoin = "party_join";
        public const string PartyInvite = "party_invite";
        public const string PartyInviteList = "party_invite_list";
        public const string PartyInviteReject = "party_invite_reject";
        public const string PartyInviteRevoke = "party_invite_revoke";
        public const string PartyInvitesUpdated = "party_invites_updated";
        public const string PartyLeave = "party_leave";
        public const string PartyTransferLeader = "party_transfer_leader";
        public const string PartyHeartbeat = "party_heartbeat";
        public const string PartySetState = "party_set_state";
        public const string PartyUpdated = "party_updated";
        public const string RoomGet = "room_get";
        public const string RoomList = "room_list_v2";
        public const string RoomPrivateCreate = "room_private_create";
        public const string RoomCredential = "room_credential";
        public const string RoomLeave = "room_leave";
        public const string RoomConnect = "room_connect";
        public const string LocalRoomJoin = "local_room_join";
        public const string LocalRoomData = "local_room_data";
        public const string LocalRoomLeave = "local_room_leave";
        public const string LocalRoomMessage = "local_room_message";
        public const string Error = "error";
        public const string Ping = "ping";
        public const string Pong = "pong";
    }
}
