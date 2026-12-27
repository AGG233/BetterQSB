using Mirror;

namespace QSB.TravelJournal;

// Client -> host. Every handler derives the author from conn.identity.netId.
public struct JournalHello : NetworkMessage
{
	public string ResumeToken;
	public string JourneyId;
	public int Protocol;
}

public struct JournalRetract : NetworkMessage
{
	public string JourneyId;
	public string Id;
	public int Version;
}

public struct JournalUpsert : NetworkMessage
{
	public string JourneyId;
	public string EntryJson;
}

public struct JournalFinalOffer : NetworkMessage
{
	public string JourneyId;
}

public struct JournalFinalEntry : NetworkMessage
{
	public string JourneyId;
	public int Round;
	public string EntryJson;
}

public struct JournalFinalDone : NetworkMessage
{
	public string JourneyId;
	public int Round;
	public int Count;
}

// Host -> submitting client. The client only marks a round as submitted after
// the host has actually stored its entries and accepted the matching done count.
public struct JournalFinalAck : NetworkMessage
{
	public string JourneyId;
	public int Round;
	public int Count;
}

// Host -> companion client. These are only ever sent with conn.Send to a
// connection whose identity is a companion; they are never broadcast.
public struct JournalSnapshotEntry : NetworkMessage
{
	public string JourneyId;
	public string EntryJson;
}

public struct JournalSnapshotDone : NetworkMessage
{
	public string JourneyId;
	public int Count;
	public int Protocol;
}

public struct JournalForward : NetworkMessage
{
	public string JourneyId;
	public string EntryJson;
}

public struct JournalFinalRequest : NetworkMessage
{
	public string JourneyId;
	public int Round;
	public float Timeout;
}

public struct JournalFinalResultEntry : NetworkMessage
{
	public string JourneyId;
	public int Round;
	public string EntryJson;
}

public struct JournalFinalResultDone : NetworkMessage
{
	public string JourneyId;
	public int Round;
	public int Count;
}
