using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Cysj.Online
{
    /// <summary>Holds the stable public configuration needed to create an Online client.</summary>
    public sealed class OnlineClientConfig
    {
        public string GatewayUrl { get; set; } = string.Empty;
        public string GameId { get; set; } = string.Empty;
        public string DefaultQueueName { get; set; } = string.Empty;
        /// <summary>Covers DNS, TCP, and TLS handshake time during mobile-network cold start.</summary>
        public TimeSpan GatewayConnectTimeout { get; set; } = TimeSpan.FromSeconds(30);
        public TimeSpan GatewayRecoveryConnectTimeout { get; set; } = TimeSpan.FromSeconds(5);
        public int GatewayRecoveryAttempts { get; set; } = 3;
        public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(20);
    }

    /// <summary>Holds the platform player session, kept in memory only.</summary>
    public sealed class OnlineSession
    {
        internal OnlineSession(string token) { Token = token; }
        internal string Token { get; }
        public string UserId { get; internal set; } = string.Empty;
        public string GameId { get; internal set; } = string.Empty;
        public long OnlineCompatibilityRevision { get; internal set; }
        public long ExpiresAtUnixSeconds { get; internal set; }
    }

    /// <summary>Describes the regular preferences a client may choose in a Match Admission.</summary>
    public sealed class MatchJoinOptions
    {
        /// <summary>Single-player rank score, range 0..9007199254740991; authenticity is not verified.</summary>
        public long? RankScore { get; set; }
        /// <summary>For a ranked Party, the party leader supplies every member's score; mutually exclusive with RankScore.</summary>
        public Dictionary<string, long> MemberRankScores { get; set; }
        public JObject Preferences { get; set; } = new JObject();
        public string PartyId { get; set; } = string.Empty;
        public long? PartyRevision { get; set; }
        public string IdempotencyKey { get; set; } = string.Empty;
        public string TargetRoomId { get; set; } = string.Empty;
        public bool AllowCreate { get; set; } = true;
    }

    /// <summary>Provides a stable error code without carrying tokens, SDP, or full payloads.</summary>
    public sealed class OnlineException : Exception
    {
        public OnlineException(string code, string message, string requestId = "") : base(message)
        {
            Code = code;
            RequestId = requestId;
        }

        public string Code { get; }
        public string RequestId { get; }
    }

    /// <summary>Describes a Room user message whose channel source has been validated.</summary>
    public sealed class RoomMessage
    {
        public string RoomId { get; internal set; } = string.Empty;
        public string Channel { get; internal set; } = string.Empty;
        public int OpCode { get; internal set; }
        public byte[] Data { get; internal set; } = Array.Empty<byte>();
        public bool Reliable { get; internal set; }

        /// <summary>Parses the message payload into a user-specified JSON type.</summary>
        public T Json<T>() => RoomJson.Decode<T>(Data);
    }

    /// <summary>Confirms that Room credentials were issued and cached in the current Socket; contains no connection material or ICE configuration.</summary>
    public sealed class RoomCredentialReceipt
    {
        public string RoomId { get; internal set; } = string.Empty;
        public long RoomGeneration { get; internal set; }
        public long PresenceEpoch { get; internal set; }
        public long ExpiresAtMillis { get; internal set; }
    }

    /// <summary>Chat group operation result; Available=false means the current host has no chat group capability, and the game should hide related entry points.</summary>
    public sealed class ChatGroupResult
    {
        public bool Available { get; internal set; }
    }

    /// <summary>Public profile of the inviter; Name/Avatar may be empty strings, and the SDK makes a best effort to fill them from the host profile.</summary>
    public sealed class RoomInviter
    {
        public string Id { get; internal set; } = string.Empty;
        public string Name { get; internal set; } = string.Empty;
        public string Avatar { get; internal set; } = string.Empty;
    }

    /// <summary>The Room invitation that launched this page; RoomId is passed directly to JoinRoomByIdAsync, and the platform still decides whether the Room can be entered.</summary>
    public sealed class RoomInvite
    {
        public string RoomId { get; internal set; } = string.Empty;
        public RoomInviter Inviter { get; internal set; } = new RoomInviter();
    }

    /// <summary>Result of reading the invitation; Available=false means the host has no invitation capability, and Invite=null means this launch did not come from an invitation or it was already read.</summary>
    public sealed class RoomInviteResult
    {
        public bool Available { get; internal set; }
        public RoomInvite Invite { get; internal set; }
    }

    /// <summary>One host chat message received by a Room in a chat group; SenderId is the sender's roleId, including messages you sent yourself.</summary>
    public sealed class ChatMessage
    {
        public string RoomId { get; internal set; } = string.Empty;
        public int TeamId { get; internal set; }
        public string SenderId { get; internal set; } = string.Empty;
        public string Text { get; internal set; } = string.Empty;
    }

    /// <summary>Describes automatic reconnect progress within the Room offline grace.</summary>
    public sealed class RoomReconnectEvent
    {
        public string RoomId { get; internal set; } = string.Empty;
        public int Attempt { get; internal set; }
    }

    /// <summary>Tells the game to pause sending input to a Room that is switching generation.</summary>
    public sealed class RoomTransferStartedEvent
    {
        public string RoomId { get; internal set; } = string.Empty;
        public long TargetGeneration { get; internal set; }
    }

    /// <summary>Tells the game that the Room has recovered at a new platform runtime location, with the actual pause duration.</summary>
    public sealed class RoomTransferCompletedEvent
    {
        public string RoomId { get; internal set; } = string.Empty;
        public long Generation { get; internal set; }
        public long PauseMilliseconds { get; internal set; }
    }
}
