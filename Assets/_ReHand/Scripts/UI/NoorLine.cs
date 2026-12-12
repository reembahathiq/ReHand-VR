using System;
using UnityEngine;

namespace ReHand.UI
{
    /// <summary>One sentence of Noor: a fixed ID, the Arabic text and an optional recorded voice.</summary>
    [Serializable]
    public class NoorLine
    {
        [Tooltip("Fixed ID, e.g. LR_WELCOME. The voice file must be named <ID>.wav.")]
        public string id;

        [TextArea(2, 4)]
        public string text;

        [Tooltip("Optional. Auto-linked from Assets/_ReHand/Audio/Noor/<ID>.wav (menu ReHand > Link Noor Voice Files).")]
        public AudioClip voice;
    }
}
