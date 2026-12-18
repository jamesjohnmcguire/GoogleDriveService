/////////////////////////////////////////////////////////////////////////////
// <copyright file="BaseService.cs" company="James John McGuire">
// Copyright © 2017 - 2026 James John McGuire. All Rights Reserved.
// </copyright>
/////////////////////////////////////////////////////////////////////////////

namespace DigitalZenWorks.BackUp.Library;

using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Extensions.Logging;

#nullable enable
/// <summary>
/// Account Service class.
/// </summary>
/// <param name="account">The account configuration for the service.</param>
/// <param name="settings">The application settings used by the service.</param>
/// <param name="logger">The optional logger for backup operations.</param>
public abstract class BaseService(
		Account account,
		Settings settings,
		ILogger<BackUpService>? logger = null)
{
	private readonly Account account = account;
	private readonly ILogger<BackUpService>? logger = logger;
	private readonly Settings settings = settings;
	private TraversalContext? traversalContext;

	/// <summary>
	/// Gets the account data.
	/// </summary>
	/// <value>The account data.</value>
	public Account Account { get => account; }

	/// <summary>
	/// Gets or sets a value indicating whether to skip removing
	/// abandoned remote items.
	/// </summary>
	public bool IgnoreAbandoned { get; set; }

	/// <summary>
	/// Gets the logger service.
	/// </summary>
	/// <value>The logger service.</value>
	public ILogger<BackUpService>? Logger { get => logger; }

	/// <summary>
	/// Gets the application settings.
	/// </summary>
	public Settings Settings
	{
		get => settings;
	}

	/// <summary>
	/// Gets or sets the traversal context used to expand exclusion templates
	/// relative to each directory during backup. The context holds global
	/// templates and base exclusions; it does not track traversal depth.
	/// </summary>
	protected TraversalContext? TraversalContext
	{
		get => traversalContext;
		set => traversalContext = value;
	}

	/// <summary>
	/// Determines whether an item, either a directory or file, should be
	/// processed during backup.
	/// </summary>
	/// <remarks>At the point of this method being called, path should be an
	/// existing valid, fully qualified path.</remarks>
	/// <param name="path">The path of the item to process.</param>
	/// <param name="excludes">The collection of excludes to check against. A
	/// null collection applies no explicit exclusions.</param>
	/// <returns><c>true</c> if the item should be processed. The result is
	/// <c>false</c> for missing items, symbolic links, reparse points, or
	/// items that match an exclusion.</returns>
	internal static bool ShouldProcessItem(
		string path, ICollection<Exclude> excludes)
	{
		bool processItem = false;

		ArgumentNullException.ThrowIfNull(path);

		bool exists = File.Exists(path) || Directory.Exists(path);

		if (exists == true)
		{
			bool isSymLink = IsSymLink(path);

			if (isSymLink == false)
			{
				if (excludes == null)
				{
					// An awkward and unlikely edge case, but if excludes
					// is null, then we should process the item.
					processItem = true;
				}
				else
				{
					bool isMatch = false;

					foreach (Exclude exclude in excludes)
					{
						bool itemCheck =
							TraversalContext.IsExcludeMatch(path, exclude);

						if (itemCheck == true)
						{
							isMatch = true;
							break;
						}
					}

					if (isMatch == false)
					{
						processItem = true;
					}
				}
			}
		}

		return processItem;
	}

	/// <summary>
	/// Determines whether an excluded item should be removed remotely.
	/// </summary>
	/// <remarks>This method assumes the item has already been
	/// excluded from uploading.</remarks>
	/// <param name="path">The path to remove.</param>
	/// <param name="excludes">The collection of excludes.</param>
	/// <returns><c>true</c> if the exclusion calls for remote removal, or
	/// <c>false</c> if it keeps the item.</returns>
	internal static bool ShouldRemoveItem(
		string path, ICollection<Exclude> excludes)
	{
		bool removeItem = false;

		Exclude? exclude = GetExclude(path, excludes);

		ArgumentNullException.ThrowIfNull(exclude);

		if (exclude != null)
		{
			if (exclude.KeepOnRemote == false)
			{
				removeItem = true;
			}
		}

		return removeItem;
	}

	private static Exclude? GetExclude(
		string path,
		ICollection<Exclude> excludes)
	{
		Exclude? exclude = null;

		if (excludes != null)
		{
			foreach (Exclude checkExclude in excludes)
			{
				bool isMatch =
					TraversalContext.IsExcludeMatch(path, checkExclude);

				if (isMatch == true)
				{
					exclude = checkExclude;
					break;
				}
			}
		}

		return exclude;
	}

	/// <summary>
	/// Checks the filesystem entry for a link target or reparse point.
	/// </summary>
	/// <param name="path">The path of the entry to check.</param>
	/// <returns><c>true</c> if the entry has a link target or is marked as
	/// a reparse point, or <c>false</c> otherwise.</returns>
	private static bool IsSymLink(string path)
	{
		bool isSymLink = false;
		DirectoryInfo directoryInfo = new(path);

		bool hasReparsePoint =
			directoryInfo.Attributes.HasFlag(FileAttributes.ReparsePoint);

		if (hasReparsePoint == true || directoryInfo.LinkTarget != null)
		{
			isSymLink = true;
		}

		return isSymLink;
	}
}
