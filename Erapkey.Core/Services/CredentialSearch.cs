using System;
using System.Collections.Generic;
using System.Linq;
using Unidecode.NET;

namespace Erapkey.Core.Services
{
    /// <summary>
    /// The search of the entries list: a case-insensitive part of a text, also after transliteration to Latin
    /// on both sides, so Cyrillic or accented text is found by its Latin spelling.
    /// </summary>
    public sealed class CredentialSearch
    {
        private readonly string _query;
        private readonly string _normalizedQuery;

        public CredentialSearch(string query)
        {
            _query = query;
            _normalizedQuery = query.Unidecode();
        }

        /// <summary>Whether any of the texts of an entry matches: name, notes and the texts of its type.</summary>
        public bool MatchesAny(IEnumerable<string> values) => values.Any(Matches);

        public bool Matches(string value) =>
            value is not null
            && (value.Contains(_query, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(_normalizedQuery)
                    && value.Unidecode().Contains(_normalizedQuery, StringComparison.OrdinalIgnoreCase)));
    }
}
