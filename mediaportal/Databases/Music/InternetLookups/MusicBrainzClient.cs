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
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MediaPortal.GUI.Library;
using Newtonsoft.Json.Linq;

namespace MediaPortal.Music.Database
{
  /// <summary>
  /// Client for the MusicBrainz web service (WS/2) plus the Wikipedia API.
  ///
  /// MusicBrainz is free, needs no API key and allows one request per second for
  /// anonymous clients. All requests are routed through this class so the rate
  /// limit is respected in one place.
  /// </summary>
  internal static class MusicBrainzClient
  {
    #region constants

    private const string WsBase = "https://musicbrainz.org/ws/2/";
    private const string UserAgent = "MediaPortal/1.39 ( https://www.team-mediaportal.com )";

    /// <summary>Prefix used as pseudo URL in <see cref="AllMusicArtistMatch.ArtistUrl"/>.</summary>
    public const string UrlPrefix = "mbid:";

    private const int MaxBiographyLength = 4000;
    private const int MaxGenreCount = 6;

    private static readonly TimeSpan RequestInterval = TimeSpan.FromMilliseconds(1100);
    private static readonly object RequestLock = new object();
    private static readonly Regex QuerySpecialChars = new Regex(@"[\\""\(\)\[\]\{\}\^~:\+\-!?*|&]", RegexOptions.Compiled);
    private static DateTime _lastRequest = DateTime.MinValue;

    #endregion

    #region public url helpers

    public static string ArtistUrl(string mbid)
    {
      return UrlPrefix + mbid;
    }

    public static string AlbumUrl(string mbid)
    {
      return UrlPrefix + mbid;
    }

    /// <summary>
    /// Extracts a MusicBrainz id from a pseudo url created by this class. Returns an
    /// empty string when the url does not carry a valid id.
    /// </summary>
    public static string GetId(string url)
    {
      if (string.IsNullOrEmpty(url))
      {
        return string.Empty;
      }

      string id = url.Trim();
      if (id.StartsWith(UrlPrefix, StringComparison.OrdinalIgnoreCase))
      {
        id = id.Substring(UrlPrefix.Length);
      }

      Guid parsed;
      return Guid.TryParse(id, out parsed) ? id : string.Empty;
    }

    #endregion

    #region search / lookup

    public static JArray SearchArtists(string artistName, int limit)
    {
      string query = "artist:\"" + EscapeQuery(artistName) + "\"";
      JObject result = GetJson("artist/?query=" + Uri.EscapeDataString(query) + "&fmt=json&limit=" + limit);
      return result == null ? null : result["artists"] as JArray;
    }

    public static JArray SearchReleaseGroups(string albumName, string artistId, int limit)
    {
      string query = "releasegroup:\"" + EscapeQuery(albumName) + "\" AND arid:" + artistId;
      JObject result = GetJson("release-group/?query=" + Uri.EscapeDataString(query) + "&fmt=json&limit=" + limit);
      return result == null ? null : result["release-groups"] as JArray;
    }

    public static JObject LookupArtist(string artistId)
    {
      return GetJson("artist/" + artistId + "?inc=genres+tags+url-rels&fmt=json");
    }

    public static JObject LookupReleaseGroup(string releaseGroupId)
    {
      return GetJson("release-group/" + releaseGroupId + "?inc=artist-credits+genres+tags&fmt=json");
    }

    /// <summary>All release groups of an artist (albums, singles, EPs, compilations).</summary>
    public static JArray BrowseReleaseGroups(string artistId)
    {
      JObject result = GetJson("release-group?artist=" + artistId + "&fmt=json&limit=100");
      return result == null ? null : result["release-groups"] as JArray;
    }

    /// <summary>Releases (editions) of a release group, with media, tracks and labels.</summary>
    public static JArray BrowseReleases(string releaseGroupId)
    {
      JObject result = GetJson("release?release-group=" + releaseGroupId + "&inc=recordings+media+labels&fmt=json&limit=25");
      return result == null ? null : result["releases"] as JArray;
    }

    #endregion

    #region json helpers

    public static string Text(JToken node, string name)
    {
      if (node == null)
      {
        return string.Empty;
      }

      JToken token = node[name];
      if (token == null || token.Type == JTokenType.Null)
      {
        return string.Empty;
      }

      string value = token.ToString();
      return value == null ? string.Empty : value.Trim();
    }

    public static List<string> Strings(JToken array)
    {
      var result = new List<string>();
      JArray items = array as JArray;
      if (items == null)
      {
        return result;
      }

      foreach (JToken item in items)
      {
        string value = item == null ? string.Empty : item.ToString().Trim();
        if (value.Length > 0)
        {
          result.Add(value);
        }
      }

      return result;
    }

    /// <summary>Genres first, tags as fallback - both ordered by vote count.</summary>
    public static string GenreText(JToken entity)
    {
      if (entity == null)
      {
        return string.Empty;
      }

      JArray source = entity["genres"] as JArray;
      if (source == null || source.Count == 0)
      {
        source = entity["tags"] as JArray;
      }

      if (source == null || source.Count == 0)
      {
        return string.Empty;
      }

      var weighted = new List<KeyValuePair<int, string>>();
      foreach (JToken item in source)
      {
        int count;
        if (!int.TryParse(Text(item, "count"), out count))
        {
          count = 0;
        }
        weighted.Add(new KeyValuePair<int, string>(count, Text(item, "name")));
      }

      weighted.Sort(delegate (KeyValuePair<int, string> left, KeyValuePair<int, string> right)
                      {
                        return right.Key.CompareTo(left.Key);
                      });

      var names = new List<string>();
      foreach (KeyValuePair<int, string> item in weighted)
      {
        if (names.Count >= MaxGenreCount)
        {
          break;
        }
        if (item.Value.Length == 0 || names.Contains(item.Value))
        {
          continue;
        }
        // musicbrainz stores genres in lower case; capitalise for the info dialog
        names.Add(char.ToUpper(item.Value[0], CultureInfo.CurrentCulture) + item.Value.Substring(1));
      }

      return string.Join(", ", names.ToArray());
    }

    /// <summary>"1977-1995", "1977" or "" - depending on the life span of the entity.</summary>
    public static string LifeSpan(JToken entity)
    {
      if (entity == null)
      {
        return string.Empty;
      }

      JToken span = entity["life-span"];
      string begin = Text(span, "begin");
      string end = Text(span, "end");

      if (begin.Length == 0)
      {
        return end;
      }

      return end.Length == 0 ? begin : begin + "-" + end;
    }

    /// <summary>Area of an artist as text ("Deptford, United Kingdom").</summary>
    public static string AreaText(JToken entity)
    {
      if (entity == null)
      {
        return string.Empty;
      }

      string beginArea = Text(entity["begin-area"], "name");
      string area = Text(entity["area"], "name");

      if (beginArea.Length > 0 && area.Length > 0 && beginArea != area)
      {
        return beginArea + ", " + area;
      }

      return beginArea.Length > 0 ? beginArea : area;
    }

    public static string ArtistCredit(JToken entity)
    {
      if (entity == null)
      {
        return string.Empty;
      }

      JArray credit = entity["artist-credit"] as JArray;
      if (credit == null || credit.Count == 0)
      {
        return string.Empty;
      }

      var builder = new StringBuilder();
      foreach (JToken item in credit)
      {
        string name = Text(item, "name");
        if (name.Length == 0)
        {
          name = Text(item["artist"], "name");
        }
        builder.Append(name);
        builder.Append(Text(item, "joinphrase"));
      }

      return builder.ToString().Trim();
    }

    /// <summary>First four digits of an ISO date, empty when the date is unknown.</summary>
    public static string YearOf(string date)
    {
      if (string.IsNullOrEmpty(date) || date.Length < 4)
      {
        return string.Empty;
      }

      string year = date.Substring(0, 4);
      int parsed;
      return int.TryParse(year, out parsed) && parsed > 0 ? year : string.Empty;
    }

    #endregion

    #region wikipedia

    /// <summary>
    /// Short plain text biography. Variant C of the lookup rework: German and English
    /// Wikipedia are asked, the longer text wins.
    /// </summary>
    public static string WikipediaBiography(string subject)
    {
      if (string.IsNullOrEmpty(subject))
      {
        return string.Empty;
      }

      string english = WikipediaTitle("en", subject);
      string german = WikipediaTitle("de", subject);

      if (english.Length == 0 && german.Length == 0)
      {
        english = WikipediaSearch("en", subject);
        german = WikipediaSearch("de", subject);
      }

      return TrimText(Longer(english, german));
    }

    /// <summary>Short plain text album description.</summary>
    public static string WikipediaAlbum(string album, string artist)
    {
      if (string.IsNullOrEmpty(album))
      {
        return string.Empty;
      }

      string english = string.Empty;
      string german = string.Empty;

      if (!string.IsNullOrEmpty(artist))
      {
        // wikipedia names album articles "<album> (<artist> album)" resp. "(Album)"
        english = WikipediaTitle("en", album + " (" + artist + " album)");
        german = WikipediaTitle("de", album + " (Album)");
      }

      if (english.Length == 0 && german.Length == 0 && !string.IsNullOrEmpty(artist))
      {
        string query = "\"" + album + "\" \"" + artist + "\"";
        english = WikipediaSearch("en", query);
        german = WikipediaSearch("de", query);
      }

      return TrimText(Longer(english, german));
    }

    private static string Longer(string first, string second)
    {
      return second.Length > first.Length ? second : first;
    }

    private static string WikipediaTitle(string language, string title)
    {
      string url = "https://" + language + ".wikipedia.org/w/api.php?action=query&format=json&redirects=1" +
                   "&prop=extracts|pageprops&exintro=1&explaintext=1&exlimit=1&titles=" + Uri.EscapeDataString(title);

      JObject result = ParseJson(HttpGet(url));
      return ExtractFromPages(result);
    }

    private static string WikipediaSearch(string language, string query)
    {
      string url = "https://" + language + ".wikipedia.org/w/api.php?action=query&format=json" +
                   "&list=search&srlimit=1&srsearch=" + Uri.EscapeDataString(query);

      JObject result = ParseJson(HttpGet(url));
      if (result == null)
      {
        return string.Empty;
      }

      JToken hits = result.SelectToken("query.search");
      JArray search = hits as JArray;
      if (search == null || search.Count == 0)
      {
        return string.Empty;
      }

      string title = Text(search[0], "title");
      return title.Length == 0 ? string.Empty : WikipediaTitle(language, title);
    }

    private static string ExtractFromPages(JObject result)
    {
      if (result == null)
      {
        return string.Empty;
      }

      JToken pages = result.SelectToken("query.pages");
      if (pages == null)
      {
        return string.Empty;
      }

      foreach (JProperty page in pages.Children<JProperty>())
      {
        JToken pageNode = page.Value;
        if (pageNode["missing"] != null)
        {
          return string.Empty;
        }
        // disambiguation pages carry no usable text
        if (pageNode["pageprops"] != null && pageNode["pageprops"]["disambiguation"] != null)
        {
          return string.Empty;
        }
        return Text(pageNode, "extract");
      }

      return string.Empty;
    }

    /// <summary>Cut at a sentence boundary so the info dialog does not show a chopped word.</summary>
    private static string TrimText(string text)
    {
      if (string.IsNullOrEmpty(text))
      {
        return string.Empty;
      }

      string value = Regex.Replace(text, @"\s+", " ").Trim();
      if (value.Length <= MaxBiographyLength)
      {
        return value;
      }

      value = value.Substring(0, MaxBiographyLength);
      int lastSentence = value.LastIndexOf(". ", StringComparison.Ordinal);
      if (lastSentence > MaxBiographyLength / 2)
      {
        value = value.Substring(0, lastSentence + 1);
      }

      return value.Trim();
    }

    #endregion

    #region http

    private static JObject GetJson(string relativeUrl)
    {
      string body = HttpGet(WsBase + relativeUrl);
      if (body.Length == 0)
      {
        return null;
      }

      JObject result = ParseJson(body);
      if (result == null)
      {
        Log.Debug("MusicBrainzClient: could not parse response of {0}", relativeUrl);
      }

      return result;
    }

    private static JObject ParseJson(string body)
    {
      if (string.IsNullOrEmpty(body))
      {
        return null;
      }

      try
      {
        return JObject.Parse(body);
      }
      catch (Exception ex)
      {
        Log.Debug("MusicBrainzClient: invalid json ({0})", ex.Message);
        return null;
      }
    }

    /// <summary>
    /// Single place for all outgoing requests: rate limit (MusicBrainz allows one
    /// request per second), retry on 503/429 and no exception leaves this method.
    /// </summary>
    private static string HttpGet(string url)
    {
      // MusicBrainz answers with 503 ("server is currently busy") in bursts of a
      // few seconds - retries with a growing pause ride those out.
      const int maxAttempts = 5;

      for (int attempt = 1; attempt <= maxAttempts; attempt++)
      {
        HttpWebResponse response = null;
        try
        {
          Throttle();

          var request = (HttpWebRequest)WebRequest.Create(url);
          request.UserAgent = UserAgent;
          request.Accept = "application/json";
          request.Timeout = 20000;
          request.ReadWriteTimeout = 20000;
          request.KeepAlive = false;
          request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

          response = (HttpWebResponse)request.GetResponse();
          using (Stream stream = response.GetResponseStream())
          {
            if (stream == null)
            {
              return string.Empty;
            }
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
              return reader.ReadToEnd();
            }
          }
        }
        catch (WebException ex)
        {
          int status = 0;
          if (ex.Response != null)
          {
            var webResponse = ex.Response as HttpWebResponse;
            if (webResponse != null)
            {
              status = (int)webResponse.StatusCode;
            }
            ex.Response.Close();
          }

          // 503 / 429 = rate limited or server busy, 502 / 504 = gateway hiccup,
          // 0 = timeout or name resolution problem
          if (status == 503 || status == 429 || status == 502 || status == 504 || status == 0)
          {
            Log.Debug("MusicBrainzClient: HTTP {0} on attempt {1} for {2}", status, attempt, url);
            System.Threading.Thread.Sleep(1500 * attempt);
            continue;
          }

          Log.Warn("MusicBrainzClient: request failed with HTTP {0} for {1}", status, url);
          return string.Empty;
        }
        catch (Exception ex)
        {
          Log.Warn("MusicBrainzClient: request failed ({0}) for {1}", ex.Message, url);
          return string.Empty;
        }
        finally
        {
          if (response != null)
          {
            response.Close();
          }
        }
      }

      Log.Warn("MusicBrainzClient: giving up on {0}", url);
      return string.Empty;
    }

    private static void Throttle()
    {
      lock (RequestLock)
      {
        TimeSpan sinceLastRequest = DateTime.UtcNow - _lastRequest;
        if (sinceLastRequest < RequestInterval)
        {
          System.Threading.Thread.Sleep(RequestInterval - sinceLastRequest);
        }
        _lastRequest = DateTime.UtcNow;
      }
    }

    private static string EscapeQuery(string value)
    {
      if (string.IsNullOrEmpty(value))
      {
        return string.Empty;
      }

      return QuerySpecialChars.Replace(value, " ").Trim();
    }

    #endregion
  }
}
