using Mirror;
using Steamworks;
using System;
using System.Diagnostics;

namespace SteamTransport;

public class Client
{
	private SteamTransport _transport;
	private Steamworks.Callback<SteamNetConnectionStatusChangedCallback_t> _onStatusChanged;
	private bool _closed;
	private readonly Stopwatch _connectTimer = new();

	public Client(SteamTransport transport)
	{
		_transport = transport;

		_onStatusChanged = Steamworks.Callback<SteamNetConnectionStatusChangedCallback_t>.Create(t =>
		{
			if (_closed || t.m_hConn != _conn)
			{
				return;
			}

			_transport.Log($"STATUS CHANGED for {t.m_info.m_szConnectionDescription}\n" +
				$"  state = {t.m_info.m_eState}\n" +
				$"  end = {(ESteamNetConnectionEnd)t.m_info.m_eEndReason} {t.m_info.m_szEndDebug}");
			// SteamNetworkingSockets.GetDetailedConnectionStatus(t.m_hConn, out var status, 1000);
			// _transport.Log(status);

			switch (t.m_info.m_eState)
			{
				case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting:
					IsConnecting = true;
					IsConnected = false;
					break;
				case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
					IsConnecting = false;
					IsConnected = true;
					_connectTimer.Reset();
					_transport.OnClientConnected?.Invoke();
					break;
				case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
				case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
					var result = SteamNetworkingSockets.CloseConnection(_conn, t.m_info.m_eEndReason, t.m_info.m_szEndDebug, false);
					if (result != true)
					{
						_transport.Log($"[warn] close returned {result}");
					}
					_conn = HSteamNetConnection.Invalid;
					FailAndClose(TransportError.ConnectionClosed, t.m_info.m_szEndDebug);
					// OnClientDisconnected will cause mirror to shutdown the transport
					break;
			}
		});
	}

	public bool IsConnecting;
	public bool IsConnected;

	private HSteamNetConnection _conn = HSteamNetConnection.Invalid;


	public void Connect(string address)
	{
		var options = Util.MakeOptions(_transport);

		if (!string.IsNullOrEmpty(_transport.TestIpAddress))
		{
			var steamAddr = new SteamNetworkingIPAddr();
			var parsed = steamAddr.ParseString(_transport.TestIpAddress);
			if (!parsed)
			{
				FailAndClose(TransportError.DnsResolve, $"couldnt parse address {_transport.TestIpAddress} when connecting");
				return;
			}

			_conn = SteamNetworkingSockets.ConnectByIPAddress(ref steamAddr, options.Length, options);
			_transport.Log($"connecting to {steamAddr.ToDebugString()}");
		}
		else
		{
			var identity = new SteamNetworkingIdentity();
			var parsed = ulong.TryParse(address, out var steamId);
			if (!parsed)
			{
				FailAndClose(TransportError.DnsResolve, $"couldnt parse address {address} when connecting");
				return;
			}

			if (steamId == SteamUser.GetSteamID().m_SteamID)
			{
				FailAndClose(TransportError.ConnectionClosed, "Cannot connect to your own Steam ID.");
				return;
			}

			identity.SetSteamID64(steamId);

			_conn = SteamNetworkingSockets.ConnectP2P(ref identity, 0, options.Length, options);
			_transport.Log($"connecting to {identity.ToDebugString()}");
		}

		if (_conn == HSteamNetConnection.Invalid)
		{
			FailAndClose(TransportError.Unexpected, $"SteamNetworkingSockets failed to initiate connection to {address}");
			return;
		}

		IsConnecting = true;
		_connectTimer.Restart();
	}

	public void Send(ArraySegment<byte> segment, int channelId)
	{
		if (_closed || _conn == HSteamNetConnection.Invalid)
		{
			return;
		}

		var result = _conn.Send(segment, channelId);
		if (result != EResult.k_EResultOK)
		{
			_transport.Log($"[warn] send returned {result}");
		}
		_transport.OnClientDataSent?.Invoke(segment, channelId);
	}

	public void Receive()
	{
		if (_closed || _conn == HSteamNetConnection.Invalid)
		{
			return;
		}

		if (IsConnecting && _transport.Timeout > 0 && _connectTimer.ElapsedMilliseconds >= _transport.Timeout)
		{
			FailAndClose(TransportError.Timeout, $"Connection timed out after {_transport.Timeout}ms.");
			return;
		}

		var ppOutMessages = new IntPtr[Util.MaxMessages];
		var numMessages = SteamNetworkingSockets.ReceiveMessagesOnConnection(_conn, ppOutMessages, ppOutMessages.Length);
		for (var i = 0; i < numMessages; i++)
		{
			var (segment, channelId) = Util.Receive(ppOutMessages[i]);
			_transport.OnClientDataReceived?.Invoke(segment, channelId);
		}
	}

	public void Flush()
	{
		if (_closed || _conn == HSteamNetConnection.Invalid)
		{
			return;
		}

		var result = SteamNetworkingSockets.FlushMessagesOnConnection(_conn);
		if (result != EResult.k_EResultOK && result != EResult.k_EResultIgnored) // flush does ignored when connecting. dont log cuz spam
		{
			_transport.Log($"[warn] flush returned {result}");
		}
	}

	private void FailAndClose(TransportError error, string reason)
	{
		if (_closed)
		{
			return;
		}

		_transport.OnClientError?.Invoke(error, reason);
		Close(invokeError: false);
	}

	public void Close() => Close(invokeError: true);

	private void Close(bool invokeError)
	{
		if (_closed)
		{
			return;
		}

		_closed = true;
		_connectTimer.Reset();

		// theres a weird case where we arent doing an intentional disconnect but there isnt a status change disonnect either
		// not sure whats going on there, but ill slap a stack trace on it

		_transport.Log($"client close\n{Environment.StackTrace}");
		if (_conn != HSteamNetConnection.Invalid)
		{
			var result = SteamNetworkingSockets.CloseConnection(_conn, 0, "client closed connection", false);
			if (result != true)
			{
				_transport.Log($"[warn] client close returned {result}");
			}
			_conn = HSteamNetConnection.Invalid;
		}

		IsConnecting = false;
		IsConnected = false;

		// its not an error for us to close ourselves intentionally
		// but we do it anyway cuz above comment
		if (invokeError)
		{
			_transport.OnClientError?.Invoke(TransportError.ConnectionClosed, "client closed connection for unknown reason! turn on \"[DEBUG] Debug Mode\" and \"[DEBUG] Hook Debug Logs\", try again, and report all logs shown!");
		}

		_transport.OnClientDisconnected?.Invoke();
		_onStatusChanged?.Dispose();
	}
}
