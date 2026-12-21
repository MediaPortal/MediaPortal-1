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
using System.Globalization;
using System.Linq;
using System.Text;
using MediaPortal.GUI.Library;
using Newtonsoft.Json.Linq;

namespace MediaPortal.Music.Database
{
  /// <summary>
  /// Class that converts data retrieved from MusicBrainz (and optionally Wikipedia)
  /// into database objects <see cref="AlbumInfo"/>.
  /// </summary>
  public class MusicAlbumInfo
  {

    #region Variables

    private string _artist = string.Empty;
    private string _strTitle = string.Empty;
    private string _strTitle2 = string.Empty;
    private string _strDateOfRelease = string.Empty;
    private string _strGenre = string.Empty;
    private string _strTones = string.Empty;
    private string _strStyles = string.Empty;
    private string _strReview = string.Empty;
    private string _strImageURL = string.Empty;
    private string _albumUrl = string.Empty;
    private string _strAlbumPath = string.Empty;
    private int _iRating;
    private string _strTracks = string.Empty;
    private bool _bLoaded;

    #endregion

    #region Properties

    public string Artist
    {
      get { return _artist; }
      set { _artist = value.Trim(); }
    }

    public string Title
    {
      get { return _strTitle; }
      set { _strTitle = value.Trim(); }
    }

    public string Title2
    {
      get { return _strTitle2; }
      set { _strTitle2 = value.Trim(); }
    }

    public string DateOfRelease
    {
      get { return _strDateOfRelease; }
      set
      {
        _strDateOfRelease = value.Trim();
        try
        {
          int iYear = Int32.Parse(_strDateOfRelease);
        }
        catch (Exception)
        {
          _strDateOfRelease = "0";
        }
      }
    }

    public string Genre
    {
      get { return _strGenre; }
      set { _strGenre = value.Trim(); }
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

    public string Review
    {
      get { return _strReview; }
      set { _strReview = value.Trim(); }
    }

    public string ImageURL
    {
      get { return _strImageURL; }
      set { _strImageURL = value.Trim(); }
    }

    public string AlbumURL
    {
      get { return _albumUrl; }
      set { _albumUrl = value.Trim(); }
    }

    public string AlbumPath
    {
      get { return _strAlbumPath; }
      set { _strAlbumPath = value.Trim(); }
    }

    public int Rating
    {
      get { return _iRating; }
      set { _iRating = value; }
    }

    public string Tracks
    {
      get
      {
        string strFormattedTracks = string.Empty;
        string[] strTracks = _strTracks.Split(new char[] {'|'});
        foreach (string track in strTracks)
        {
          string[] strTrackParts = track.Split(new char[] {'@'});

          if( strTrackParts.Count() < 3)
          {
            continue;
          }
          int iDuration;
          int.TryParse(strTrackParts[2], out iDuration);
          string strDuration = MediaPortal.Util.Utils.SecondsToHMSString(iDuration);
          strFormattedTracks = strFormattedTracks + strTrackParts[0] + " - " + strTrackParts[1] + " " + strDuration + "\n";
        }
        return strFormattedTracks;
      }
      set { _strTracks = value; }
    }

    public bool Loaded
    {
      get { return _bLoaded; }
      set { _bLoaded = value; }
    }

    #endregion

    #region Public Methods

    /// <summary>
    /// Take the pseudo url of a release group (see <see cref="AllmusicSiteScraper.GetAlbumUrl"/>)
    /// and load the album details from MusicBrainz.
    /// </summary>
    /// <param name="strUrl">Url of the album</param>
    /// <returns>True if the lookup was successful</returns>
    public bool Parse(string strUrl)
    {
      string releaseGroupId = MusicBrainzClient.GetId(strUrl);
      if (releaseGroupId.Length == 0)
      {
        Log.Debug("MusicAlbumInfo.Parse: not a MusicBrainz url: {0}", strUrl);
        return false;
      }

      JObject group = MusicBrainzClient.LookupReleaseGroup(releaseGroupId);
      if (group == null)
      {
        Log.Debug("MusicAlbumInfo.Parse: no data for release group {0}", releaseGroupId);
        return false;
      }

      string albumTitle = MusicBrainzClient.Text(group, "title");
      string albumArtist = MusicBrainzClient.ArtistCredit(group);
      if (albumArtist.Length == 0)
      {
        albumArtist = MusicBrainzClient.Text(group["artist"], "name");
      }

      JArray releases = MusicBrainzClient.BrowseReleases(releaseGroupId);
      JToken release = PickRelease(releases);

      string date = MusicBrainzClient.Text(group, "first-release-date");
      if (date.Length == 0 && release != null)
      {
        date = MusicBrainzClient.Text(release, "date");
      }

      var iYear = 0;
      int.TryParse(MusicBrainzClient.YearOf(date), out iYear);

      // styles: what MusicBrainz knows about the release itself
      var styles = new List<string>();
      string primaryType = MusicBrainzClient.Text(group, "primary-type");
      if (primaryType.Length > 0)
      {
        styles.Add(primaryType);
      }
      styles.AddRange(MusicBrainzClient.Strings(group["secondary-types"]));
      if (release != null)
      {
        string status = MusicBrainzClient.Text(release, "status");
        if (status.Length > 0)
        {
          styles.Add(status);
        }
        string label = LabelOf(release);
        if (label.Length > 0)
        {
          styles.Add(label);
        }
      }

      string review = string.Empty;
      if (MusicBrainzScraper.WikipediaBiographyEnabled && albumTitle.Length > 0)
      {
        review = MusicBrainzClient.WikipediaAlbum(albumTitle, albumArtist);
      }

      var album = new AlbumInfo
        {
          Album = albumTitle,
          Artist = albumArtist,
          AlbumArtist = albumArtist,
          Genre = MusicBrainzClient.GenreText(group),
          Tones = string.Empty,
          Styles = string.Join(", ", styles.ToArray()),
          Review = review,
          // Cover Art Archive serves the front cover of a release group without an api key
          Image = "https://coverartarchive.org/release-group/" + releaseGroupId + "/front-500",
          Rating = 0,
          Tracks = BuildTrackList(release),
          Year = iYear
        };

      Set(album);

      Loaded = true;
      Log.Debug("MusicAlbumInfo.Parse: loaded '{0}' by '{1}' ({2}, {3} tracks, review {4} chars)", albumTitle,
                albumArtist, iYear, album.Tracks.Length == 0 ? 0 : album.Tracks.Split('|').Length - 1, review.Length);
      return true;
    }

    public void Set(AlbumInfo album)
    {
      Artist = album.Artist;
      Title = album.Album;
      _strDateOfRelease = String.Format("{0}", album.Year);
      Genre = album.Genre;
      Tones = album.Tones;
      Styles = album.Styles;
      Review = album.Review;
      ImageURL = album.Image;
      Rating = album.Rating;
      Tracks = album.Tracks;
      Title2 = "";
      Loaded = true;
    }

    /// <summary>
    /// Return the Album Info
    /// </summary>
    /// <returns></returns>
    public AlbumInfo Get()
    {
     var album = new AlbumInfo();
      if (_bLoaded)
      {
        int iYear;

        album.Artist = _artist;
        album.Album = _strTitle;
        Int32.TryParse(_strDateOfRelease, out iYear);
        album.Year = iYear;
        album.Genre = _strGenre;
        album.Tones = _strTones;
        album.Styles = _strStyles;
        album.Review = _strReview;
        album.Image = _strImageURL;
        album.Rating = _iRating;
        album.Tracks = _strTracks;

      }
      return album;
    }

    #endregion

    #region private methods

    /// <summary>
    /// Pick the edition to show: official releases first, then the earliest date,
    /// preferably one that carries a track list.
    /// </summary>
    private static JToken PickRelease(JArray releases)
    {
      if (releases == null || releases.Count == 0)
      {
        return null;
      }

      JToken best = null;
      string bestKey = null;

      foreach (JToken release in releases)
      {
        string status = MusicBrainzClient.Text(release, "status");
        string date = MusicBrainzClient.Text(release, "date");
        JArray media = release["media"] as JArray;
        var hasTracks = media != null && media.Count > 0;

        string key = (status == "Official" ? "0" : "1") + "|" +
                     (hasTracks ? "0" : "1") + "|" +
                     (date.Length > 0 ? date.PadRight(10, '0') : "9999-99-99");

        if (bestKey == null || string.Compare(key, bestKey, StringComparison.Ordinal) < 0)
        {
          bestKey = key;
          best = release;
        }
      }

      return best;
    }

    private static string LabelOf(JToken release)
    {
      JArray labelInfo = release["label-info"] as JArray;
      if (labelInfo == null)
      {
        return string.Empty;
      }

      foreach (JToken info in labelInfo)
      {
        string name = MusicBrainzClient.Text(info["label"], "name");
        if (name.Length > 0)
        {
          return name;
        }
      }

      return string.Empty;
    }

    /// <summary>
    /// Build the track list in the format the info dialog expects: number@title@seconds|
    /// </summary>
    private static string BuildTrackList(JToken release)
    {
      if (release == null)
      {
        return string.Empty;
      }

      JArray media = release["media"] as JArray;
      if (media == null)
      {
        return string.Empty;
      }

      var tracks = new StringBuilder();
      var index = 0;

      foreach (JToken medium in media)
      {
        JArray trackList = medium["tracks"] as JArray;
        if (trackList == null)
        {
          continue;
        }

        // multi disc releases get "<disc>-<track>" so the numbers stay unique
        string disc = media.Count > 1 ? MusicBrainzClient.Text(medium, "position") : string.Empty;

        foreach (JToken track in trackList)
        {
          index++;

          string number = MusicBrainzClient.Text(track, "number");
          if (number.Length == 0)
          {
            number = index.ToString(CultureInfo.InvariantCulture);
          }
          else if (disc.Length > 0)
          {
            number = disc + "-" + number.PadLeft(2, '0');
          }

          string title = MusicBrainzClient.Text(track, "title");
          if (title.Length == 0)
          {
            continue;
          }

          int length;
          if (!int.TryParse(MusicBrainzClient.Text(track, "length"), out length))
          {
            length = 0;
          }

          tracks.Append(number);
          tracks.Append("@");
          tracks.Append(title);
          tracks.Append("@");
          tracks.Append((length / 1000).ToString(CultureInfo.InvariantCulture));
          tracks.Append("|");
        }
      }

      return tracks.ToString();
    }

    #endregion
  }
}
