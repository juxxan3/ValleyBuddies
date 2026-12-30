using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using StardewValley;
using StardewValley.Characters;

namespace ValleyBuddies.Systems.Childhood;

/// <summary>
/// What a family has lived with one of their children: each thing once, with its day. It goes in the save with the little one, and
/// with their profile when they grow up.
/// </summary>
internal sealed class ChildAlbum
{
    internal const string Key = "juxxan3.ValleyBuddies/album";

    internal const string Night = "night", Word = "word", Steps = "steps", Story = "story", Drawing = "drawing", Ride = "ride", Hide = "hide", Storm = "storm",
        Homework = "homework", School = "school", Friends = "friends", Essay = "essay", Diploma = "diploma", Tooth = "tooth", Grown = "grown", House = "house",
        Date = "date", Supper = "supper", Ring = "ring", Wedding = "wedding", Quarrel = "quarrel", News = "news", Birth = "birth", Shop = "shop", Rain = "rain", ShopYear = "shopyear", Market = "market";

    /// <summary>In the order in which they are usually lived: the order of the pages.</summary>
    internal static readonly string[] Moments = { Night, Word, Steps, Story, Drawing, Ride, Hide, Storm, School, Tooth, Friends, Essay, Diploma, Grown, House, Date, Supper, Ring, Wedding, Quarrel, News, Birth, Shop, Market, Rain, ShopYear };

    private readonly Dictionary<string, (int Day, string What)> _pages = new(StringComparer.Ordinal);

    internal int Count => _pages.Count;

    internal static ChildAlbum Of(Character child) => Read(child.modData.TryGetValue(Key, out string? text) ? text : null);

    /// <param name="text">For example <c>night=12|word=40:hen</c>.</param>
    internal static ChildAlbum Read(string? text)
    {
        var album = new ChildAlbum();
        foreach (string page in (text ?? string.Empty).Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            int cut = page.IndexOf('=');
            if (cut < 1 || !Moments.Contains(page[..cut]))
                continue;
            string[] parts = page[(cut + 1)..].Split(':', 2);
            if (int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int day))
                album._pages[page[..cut]] = (day, parts.Length > 1 ? parts[1] : string.Empty);
        }
        return album;
    }

    internal string Line() => string.Join('|', _pages.Select(static page => page.Value.What.Length == 0
        ? string.Create(CultureInfo.InvariantCulture, $"{page.Key}={page.Value.Day}")
        : string.Create(CultureInfo.InvariantCulture, $"{page.Key}={page.Value.Day}:{page.Value.What}")));

    internal bool Has(string moment) => _pages.ContainsKey(moment);

    /// <summary>The day it was, or -1.</summary>
    internal int DayOf(string moment) => _pages.TryGetValue(moment, out var page) ? page.Day : -1;

    /// <summary>What is remembered of it: the first word, or who the first story was about.</summary>
    internal string WhatOf(string moment) => _pages.TryGetValue(moment, out var page) ? page.What : string.Empty;

    /// <summary>Only the first time counts.</summary>
    internal bool Add(string moment, int day, string what = "") => !_pages.ContainsKey(moment) && Set(moment, day, what);

    /// <summary>For what happens again and again, only the last time is kept.</summary>
    internal bool Set(string moment, int day, string what = "")
    {
        if (!Moments.Contains(moment))
            return false;
        _pages[moment] = (day, new string(what.Where(static letter => char.IsLetterOrDigit(letter) || letter is '_' or '.' or ',' or '-').Take(60).ToArray()));
        return true;
    }

    internal void Write(Child child) => child.modData[Key] = Line();
}
