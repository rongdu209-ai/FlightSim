using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Text radio: short messages from the tower, the wingman, the tanker and so on.
/// The HUD shows the most recent ones for a few seconds.
/// </summary>
public static class Radio
{
    public struct Message
    {
        public string text;
        /// <summary>Game time (Time.time) the message was sent.</summary>
        public float time;
    }

    /// <summary>How long a message stays on screen (seconds of game time).</summary>
    public const float DisplayTime = 9f;
    const int MaxMessages = 5;

    /// <summary>Oldest first.</summary>
    public static readonly List<Message> Log = new List<Message>();

    public static void Say(string sender, string text)
    {
        Message message = new Message();
        message.text = sender + ": " + text;
        message.time = Time.time;
        Log.Add(message);
        if (Log.Count > MaxMessages) Log.RemoveAt(0);
    }

    public static void Clear()
    {
        Log.Clear();
    }
}
