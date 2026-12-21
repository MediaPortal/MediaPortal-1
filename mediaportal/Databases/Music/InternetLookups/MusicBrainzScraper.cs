#region Copyright (C) 2005-2026 Team MediaPortal

// Copyright (C) 2005-2026 Team MediaPortal
// http://www.team-mediaportal.com
// 
// MediaPortal is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 2 of the License, or
// (at your option) any later version.
// 
// MediaPortal is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
// 
// You should have received a copy of the GNU General Public License
// along with MediaPortal. If not, see <http://www.gnu.org/licenses/>.

#endregion

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using MediaPortal.GUI.Library;
using MediaPortal.Profile;
using Newtonsoft.Json.Linq;

namespace MediaPortal.Music.Database
{
  /// <summary>
  /// Artist and album lookup for the music views.
  ///
  /// Queries MusicBrainz WS/2 via <see cref="MusicBrainzClient"/>.
  /// The returned "urls" are pseudo urls of the form "mbid:&lt;guid&gt;" which
  /// <see cref="MusicArtistInfo.Parse"/> and <see cref="MusicAlbumInfo.Parse"/> resolve.
  /// </summary>
  public class MusicBrainzScraper
  {
    #region variables

    private static readonly Regex BracketRegEx = new Regex(@"\s*[\(\[\{].*?[\]\)\}]\s*", RegexOptions.Compiled);
    private static readonly Regex PunctuationRegex = new Regex(@"[^\w\s]|_", RegexOptions.Compiled);

    #endregion

    #region public settings

    /// <summary>
    /// Variant C of the lookup rework: biography and review text come from the
    /// Wikipedia API and can be switched off in MediaPortal.xml
    /// (section "musicbrainz", entry "usewikipediabio", default yes).
    /// </summary>
    public static bool WikipediaBiographyEnabled
    {
      get
      {
        try
        {
          using (Settings reader = new MPSettings())
          {
            return reader.GetValueAsBool("musicbrainz", "usewikipediabio", true);
          }
        }
        catch (Exception ex)
        {
          Log.Debug("MusicBrainzScraper: could not read setting usewikipediabio ({0})", ex.Message);
          return true;
        }
      }
    }

    #endregion

    #region public method

    /// <summary>
    /// Searches for an artist on MusicBrainz.
    /// </summary>
    /// <param name="strArtist">Artist to search for</param>
    /// <param name="possibleMatches">List of possible matches</param>
    /// <returns>True if matches are found</returns>
    public bool GetArtists(string strArtist, out List<AllMusicArtistMatch> possibleMatches)
    {
      Log.Debug("MusicBrainzScraper.  Searching-Artist: {0}", strArtist);
      possibleMatches = new List<AllMusicArtistMatch>();

      if (string.IsNullOrEmpty(strArtist))
      {
        return false;
      }

      JArray artists = MusicBrainzClient.SearchArtists(strArtist, 10);
      if (artists == null || artists.Count == 0)
      {
        Log.Debug("MusicBrainzScraper.  Searched-Artist: {0} Found: 0 matches", strArtist);
        return false;
      }

      var allMatches = new List<AllMusicArtistMatch>();
      foreach (JToken artist in artists)
      {
        string id = MusicBrainzClient.Text(artist, "id");
        string name = MusicBrainzClient.Text(artist, "name");
        if (id.Length == 0 || name.Length == 0)
        {
          continue;
        }

        var match = new AllMusicArtistMatch
          {
            Artist = name,
            ArtistUrl = MusicBrainzClient.ArtistUrl(id),
            Genre = DescribeArtist(artist),
            ImageUrl = string.Empty,
            YearsActive = MusicBrainzClient.LifeSpan(artist)
          };

        allMatches.Add(match);
      }

      // the search is fuzzy - prefer hits whose name matches the requested artist
      string cleanArtist = CleanString(strArtist);
      possibleMatches = allMatches.Where(a => CleanString(a.Artist) == cleanArtist).ToList();

      if (possibleMatches.Count == 0)
      {
        // nothing matched by name, offer the best scored results instead of failing
        possibleMatches = allMatches.Take(5).ToList();
      }

      Log.Debug("MusicBrainzScraper.  Searched-Artist: {0} Found: {1} matches", strArtist,
                possibleMatches.Count.ToString(CultureInfo.InvariantCulture));

      return possibleMatches.Count != 0;
    }

    /// <summary>
    /// Searches for an album of an artist on MusicBrainz.
    /// </summary>
    /// <param name="strAlbum">Album name to search for</param>
    /// <param name="strArtistUrl">Url of an artist <see cref="GetArtists"/></param>
    /// <param name="strAlbumUrl">Url of the album (pseudo url, see class comment)</param>
    /// <returns>True if an album was found</returns>
    public bool GetAlbumUrl(string strAlbum, string strArtistUrl, out string strAlbumUrl)
    {
      strAlbumUrl = string.Empty;

      string artistId = MusicBrainzClient.GetId(strArtistUrl);
      if (artistId.Length == 0)
      {
        Log.Debug("MusicBrainzScraper.  Searching-Album: {0} - no valid artist url ({1})", strAlbum, strArtistUrl);
        return false;
      }

      JArray groups = MusicBrainzClient.SearchReleaseGroups(strAlbum, artistId, 10);
      if (groups == null || groups.Count == 0)
      {
        Log.Debug("MusicBrainzScraper.  Searching-Album: {0} - not found", strAlbum);
        return false;
      }

      string cleanAlbum = CleanString(strAlbum);
      JToken best = null;
      int bestRank = int.MaxValue;

      foreach (JToken group in groups)
      {
        string title = MusicBrainzClient.Text(group, "title");
        string cleanTitle = CleanString(title);

        int rank;
        if (cleanTitle == cleanAlbum)
        {
          rank = 0;
        }
        else if (cleanTitle.Length > 0 && (cleanTitle.StartsWith(cleanAlbum) || cleanAlbum.StartsWith(cleanTitle)))
        {
          // e.g. "Brothers in Arms (remastered)" or a shortened search hit
          rank = 3;
        }
        else
        {
          continue;
        }

        // an album is what the user asked for, singles and EPs only as fallback
        string primaryType = MusicBrainzClient.Text(group, "primary-type");
        if (primaryType == "Album" || primaryType.Length == 0)
        {
          rank += 0;
        }
        else if (primaryType == "EP")
        {
          rank += 1;
        }
        else if (primaryType == "Single")
        {
          rank += 2;
        }
        else
        {
          rank += 3;
        }

        if (rank < bestRank)
        {
          bestRank = rank;
          best = group;
        }
      }

      if (best == null)
      {
        // no title matched - the first hit is the best scored one
        best = groups[0];
      }

      string albumId = MusicBrainzClient.Text(best, "id");
      if (albumId.Length == 0)
      {
        return false;
      }

      strAlbumUrl = MusicBrainzClient.AlbumUrl(albumId);
      Log.Debug("MusicBrainzScraper.  Searching-Album: {0} - matched '{1}' ({2}, {3})", strAlbum,
                MusicBrainzClient.Text(best, "title"), MusicBrainzClient.Text(best, "primary-type"),
                MusicBrainzClient.Text(best, "first-release-date"));

      return true;
    }

    #endregion

    #region private methods

    /// <summary>Short identity line shown in the match selection dialog.</summary>
    private static string DescribeArtist(JToken artist)
    {
      var parts = new List<string>();

      string type = MusicBrainzClient.Text(artist, "type");
      if (type.Length > 0)
      {
        parts.Add(type);
      }

      string area = MusicBrainzClient.Text(artist["area"], "name");
      if (area.Length > 0)
      {
        parts.Add(area);
      }

      string disambiguation = MusicBrainzClient.Text(artist, "disambiguation");
      if (disambiguation.Length > 0)
      {
        parts.Add(disambiguation);
      }

      return string.Join(", ", parts.ToArray());
    }

    /// <summary>
    /// Improve changes of matching artists and albums by replacing &amp; and + with "and" on both side of comparison
    /// Also remove "The" and normalise output to remove accents and finally html decode
    /// </summary>
    /// <param name="strUncleanString">artist we are searching for</param>
    /// <returns>Cleaned artist string</returns>
    private static string CleanString(string strUncleanString)
    {
      var strDecodedString = System.Web.HttpUtility.HtmlDecode(strUncleanString);

      var stFormD = strDecodedString.Normalize(NormalizationForm.FormD);
      var sb = new StringBuilder();

      foreach (var t in from t in stFormD let uc = CharUnicodeInfo.GetUnicodeCategory(t) where uc != UnicodeCategory.NonSpacingMark select t)
      {
        sb.Append(t);
      }

      var strCleanString = sb.ToString().Normalize(NormalizationForm.FormC).ToLower(CultureInfo.CurrentCulture);
      strCleanString = strCleanString.Replace("&", "and");
      strCleanString = strCleanString.Replace("+", "and");
      strCleanString = Regex.Replace(strCleanString, "^the ", "", RegexOptions.IgnoreCase);
      // attempt to remove stack endings (eg. disc2, (CD2) etc)
      Util.Utils.RemoveStackEndings(ref strCleanString);
      // try and remove any thing else in brackets at end of string eg. (remastered), (special edition), (vinyl) etc
      strCleanString = BracketRegEx.Replace(strCleanString, "$1");
      // try and repalce all punctuation to try and get a match; sometimes you have three dots in one format but two in another
      strCleanString = PunctuationRegex.Replace(strCleanString, "");
      return strCleanString.Trim();
    }

    #endregion

    #region helper methods

    /// <summary>
    /// Take a HTML node, validate and forma the inner text
    /// </summary>
    /// <param name="node">HTML Node to validate and format</param>
    /// <returns>Formatted innertext</returns>
    protected internal static string CleanInnerText(HtmlNode node)
    {
      if (node == null)
      {
        return string.Empty;
      }

      var retval = node.InnerText.Trim();
      retval = Regex.Replace(retval, @"  +", @" "); // replace multiple spaces with a single one
      retval = Regex.Replace(retval, @"(?m)(^\s+$)+", ""); // sort out indentation

      return retval;
    }

    /// <summary>
    /// Take a HTML node and validate and attribute
    /// </summary>
    /// <param name="node">HTML Node to validate and format</param>
    /// <param name="attributeName">The attribute name to check</param>
    /// <returns>The value of attribute else if it exists else an empty string</returns>
    protected internal static string CleanAttribute(HtmlNode node, string attributeName)
    {
      return node == null ? string.Empty : node.GetAttributeValue(attributeName, string.Empty);
    }

    #endregion
  }
}
