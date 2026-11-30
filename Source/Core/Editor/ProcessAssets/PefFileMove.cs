// Copyright (c) 2013-2019 Innoactive GmbH
// Licensed under the Apache License, Version 2.0
// Modifications copyright (c) 2021-2026 MindPort GmbH

using System;

namespace VRBuilder.Core.Editor.ProcessAssets
{
    /// <summary>
    /// One planned file move: the plain file name <see cref="From"/> becomes <see cref="To"/>
    /// in the same process directory. Immutable data holder; no file operation is performed here.
    /// </summary>
    public sealed class PefFileMove : IEquatable<PefFileMove>
    {
        /// <summary>
        /// The current (source) file name, without its directory.
        /// </summary>
        public string From { get; }

        /// <summary>
        /// The new (target) file name, without its directory.
        /// </summary>
        public string To { get; }

        /// <summary>
        /// Creates a move from <paramref name="from"/> to <paramref name="to"/>.
        /// </summary>
        public PefFileMove(string from, string to)
        {
            From = from;
            To = to;
        }

        public bool Equals(PefFileMove other)
        {
            return other != null
                && string.Equals(From, other.From, StringComparison.Ordinal)
                && string.Equals(To, other.To, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as PefFileMove);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = From == null ? 0 : StringComparer.Ordinal.GetHashCode(From);
                return (hash * 397) ^ (To == null ? 0 : StringComparer.Ordinal.GetHashCode(To));
            }
        }

        public override string ToString()
        {
            return $"{From} -> {To}";
        }
    }
}
