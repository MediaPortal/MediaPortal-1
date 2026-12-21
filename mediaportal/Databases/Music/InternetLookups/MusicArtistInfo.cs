#region Copyright (C) 2005-2011 Team MediaPortal

// Copyright (C) 2005-2011 Team MediaPortal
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
using System.Linq;
using MediaPortal.GUI.Library;
using Newtonsoft.Json.Linq;

namespace MediaPortal.Music.Database
{
  /// <summary>
  /// Class that converts data retrieved from MusicBrainz (and optionally Wikipedia)
  /// into database objects <see cref="ArtistInfo"/>.
  /// </summary>
  public class MusicArtistInfo
  {

    #region Variables

    private string _strArtistName = string.Empty;
    private string _strArtistPictureURL = string.Empty;
    private string _strAka = string.Empty;
    private string _strBorn = string.Empty;
    private string _strYearsActive = string.Empty;
    private string _strGenres = string.Empty;
    private string _strTones = string.Empty;
    private string _strStyles = string.Empty;
    private string _strInstruments = string.Empty;
    private string _strAmgBiography = string.Empty;
    private bool _bLoaded;

    private string _albums = string.Empty;
    private string _compilations = string.Empty;
    private string _singles = string.Empty;
    private string _misc = string.Empty;

    #endregion

    #region Properties

    public string Artist
    {
      get { return _strArtistName; }
      set { _strArtistName = value.Trim(); }
    }

    public string ImageURL
    {
      get { return _strArtistPictureURL; }
      set { _strArtistPictureURL = value.Trim(); }
    }

    public string Aka
    {
      get { return _strAka; }
      set { _strAka = value.Trim(); }
    }

    public string Born
    {
      get { return _strBorn; }
      set { _strBorn = value.Trim(); }
    }

    public string YearsActive
    {
      get { return _strYearsActive; }
      set { _strYearsActive = value.Trim(); }
    }

    public string Genres
    {
      get { return _strGenres; }
      set { _strGenres = value.Trim(); }
    }

    public string Tones
    {
      get { return _strTones; }
      set { _strTones = value.Trim(); }
    }

    public string Styles
    {
      get { return _strStyles; }
      set { _strStyles = value; }
    }

    public string Instruments
    {
      get { return _strInstruments; }
      set { _strInstruments = value.Trim(); }
    }

    public string AMGBiography
    {
      get { return _strAmgBiography; }
      set { _strAmgBiography = value.Trim(); }
    }

    public string Albums
    {
      get { return _albums; }
      set { _albums = value; }
    }

    public string Compilations
    {
      get { return _compilations; }
      set { _compilations = value; }
    }

    public string Singles
    {
      get { return _singles; }
      set { _singles = value; }
    }

    public string Misc
    {
      get
      { return _misc; }
      set { _misc = value; }
    }

    #endregion

    #region Public Methods

    /// <summary>
    /// Load the artist details from MusicBrainz. The url is the pseudo url returned by
    /// <see cref="AllmusicSiteScraper.GetArtists"/> ("mbid:&lt;guid&gt;").
    /// </summary>
    /// <param name="strUrl">Url of the artist</param>
    /// <returns>True if the lookup was sucessful</returns>
    public bool Parse(string strUrl)
    {
      string artistId = MusicBrainzClient.GetId(strUrl);
      if (artistId.Length == 0)
      {
        Log.Debug("MusicArtistInfo.Parse: not a MusicBrainz url: {0}", strUrl);
        return false;
      }

      JObject artist = MusicBrainzClient.LookupArtist(artistId);
      if (artist == null)
      {
        Log.Debug("MusicArtistInfo.Parse: no data for artist {0}", artistId);
        return false;
      }

      string name = MusicBrainzClient.Text(artist, "name");
      string type = MusicBrainzClient.Text(artist, "type");
      string area = MusicBrainzClient.AreaText(artist);
      string begin = MusicBrainzClient.Text(artist["life-span"], "begin");

      // born / formed: date of the life span plus the area the artist comes from
      var born = new List<string>();
      if (begin.Length > 0)
      {
        born.Add(begin);
      }
      if (area.Length > 0)
      {
        born.Add(area);
      }

      // styles carry what MusicBrainz knows besides genres: the type of the artist
      var styles = new List<string>();
      if (type.Length > 0)
      {
        styles.Add(type);
      }

      string biography = string.Empty;
      if (MusicBrainzScraper.WikipediaBiographyEnabled && name.Length > 0)
      {
        biography = MusicBrainzClient.WikipediaBiography(name);
      }

      var artistInfo = new ArtistInfo
        {
          Artist = name.Length > 0 ? name : string.Empty,
          Image = string.Empty,
          Born = string.Join(", ", born.ToArray()),
          YearsActive = type == "Person" ? string.Empty : MusicBrainzClient.LifeSpan(artist),
          Genres = MusicBrainzClient.GenreText(artist),
          Tones = string.Empty,
          Styles = string.Join(", ", styles.ToArray()),
          Instruments = string.Empty,
          AMGBio = biography,
          Misc = "MusicBrainz: https://musicbrainz.org/artist/" + artistId
        };

      AddDiscography(artistId, artistInfo);

      Set(artistInfo);

      _bLoaded = true;
      Log.Debug("MusicArtistInfo.Parse: loaded '{0}' (albums {1}, compilations {2}, singles {3}, bio {4} chars)",
                name, CountLines(artistInfo.Albums), CountLines(artistInfo.Compilations),
                CountLines(artistInfo.Singles), biography.Length);
      return _bLoaded;
    }

    /// <summary>
    /// Set the ArtistInfo 
    /// </summary>
    /// <param name="artist"></param>
    public void Set(ArtistInfo artist)
    {
      Artist = artist.Artist;
      Born = artist.Born;
      YearsActive = artist.YearsActive;
      Genres = artist.Genres;
      Tones = artist.Tones;
      Styles = artist.Styles;
      Instruments = artist.Instruments;
      AMGBiography = artist.AMGBio;
      ImageURL = artist.Image;
      Albums = artist.Albums;
      Compilations = artist.Compilations;
      Singles = artist.Singles;
      Misc = artist.Misc;

      _bLoaded = true;
    }

    /// <summary>
    /// Return the Artist Info
    /// </summary>
    /// <returns></returns>
    public ArtistInfo Get()
    {
      var artist = new ArtistInfo();
      if (_bLoaded)
      {
        artist.Artist = Artist;
        artist.Born = Born;
        artist.YearsActive = YearsActive;
        artist.Genres = Genres;
        artist.Tones = Tones;
        artist.Styles = Styles;
        artist.Instruments = Instruments;
        artist.AMGBio = AMGBiography;
        artist.Image = ImageURL;
        artist.Albums = Albums;
        artist.Compilations = Compilations;
        artist.Singles = Singles;
        artist.Misc = Misc;
      }
      return artist;
    }

    #endregion

    #region private methods

    /// <summary>
    /// Build the album / compilation / single lists from the release groups of the artist.
    /// </summary>
    private static void AddDiscography(string artistId, ArtistInfo artistInfo)
    {
      JArray groups = MusicBrainzClient.BrowseReleaseGroups(artistId);
      if (groups == null || groups.Count == 0)
      {
        artistInfo.Albums = string.Empty;
        artistInfo.Compilations = string.Empty;
        artistInfo.Singles = string.Empty;
        return;
      }

      var releases = new List<ReleaseEntry>();
      foreach (JToken group in groups)
      {
        string title = MusicBrainzClient.Text(group, "title");
        if (title.Length == 0)
        {
          continue;
        }

        string date = MusicBrainzClient.Text(group, "first-release-date");
        string year = MusicBrainzClient.YearOf(date);
        string primaryType = MusicBrainzClient.Text(group, "primary-type");
        List<string> secondaryTypes = MusicBrainzClient.Strings(group["secondary-types"]);

        var kind = new List<string>();
        if (primaryType.Length > 0)
        {
          kind.Add(primaryType);
        }
        else
        {
          kind.Add("Release");
        }
        kind.AddRange(secondaryTypes);

        var entry = new ReleaseEntry();
        entry.SortKey = (date.Length > 0 ? date.PadRight(10, '0') : "9999-99-99") + "|" + title.ToLowerInvariant();
        entry.Line = (year.Length > 0 ? year + " - " : string.Empty) + title + " (" +
                     string.Join(", ", kind.ToArray()) + ")" + Environment.NewLine;
        entry.PrimaryType = primaryType;
        entry.SecondaryTypes = string.Join(";", secondaryTypes.ToArray());
        releases.Add(entry);
      }

      releases.Sort(delegate(ReleaseEntry left, ReleaseEntry right)
                      {
                        return string.Compare(left.SortKey, right.SortKey, StringComparison.Ordinal);
                      });

      var albums = new System.Text.StringBuilder();
      var compilations = new System.Text.StringBuilder();
      var singles = new System.Text.StringBuilder();

      foreach (ReleaseEntry release in releases)
      {
        if (release.PrimaryType == "Single" || release.PrimaryType == "EP")
        {
          singles.Append(release.Line);
        }
        else if (release.SecondaryTypes.IndexOf("Compilation", StringComparison.OrdinalIgnoreCase) >= 0)
        {
          compilations.Append(release.Line);
        }
        else
        {
          albums.Append(release.Line);
        }
      }

      artistInfo.Albums = albums.ToString();
      artistInfo.Compilations = compilations.ToString();
      artistInfo.Singles = singles.ToString();
    }

    private static int CountLines(string text)
    {
      if (string.IsNullOrEmpty(text))
      {
        return 0;
      }

      return text.Split(new[] {Environment.NewLine}, StringSplitOptions.RemoveEmptyEntries).Length;
    }

    /// <summary>One line of the discography lists plus the data needed to sort and group it.</summary>
    private sealed class ReleaseEntry
    {
      public string SortKey = string.Empty;
      public string Line = string.Empty;
      public string PrimaryType = string.Empty;
      public string SecondaryTypes = string.Empty;
    }

    #endregion
  }
}
