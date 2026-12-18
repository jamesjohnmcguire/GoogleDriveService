/////////////////////////////////////////////////////////////////////////////
// <copyright file="GoogleServiceAccount.cs" company="James John McGuire">
// Copyright © 2017 - 2026 James John McGuire. All Rights Reserved.
// </copyright>
/////////////////////////////////////////////////////////////////////////////

namespace DigitalZenWorks.BackUp.Library;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Google.Apis.Drive.v3.Data;
using LoggingService;
using Microsoft.Extensions.Logging;

using GoogleDriveFile = Google.Apis.Drive.v3.Data.File;

/// <summary>
/// Google service account class.
/// </summary>
/// <remarks>Initializes a new instance of the
/// <see cref="GoogleServiceAccount"/> class.</remarks>
public class GoogleServiceAccount
	: BaseService, IDisposable
{
	private GoogleDrive googleDrive;
	private TraversalContext traversalContext;

	/// <summary>
	/// Initializes a new instance of the <see cref="GoogleServiceAccount"/>
	/// class.
	/// </summary>
	/// <param name="account">The account data.</param>
	/// <param name="settings">The application settings.</param>
	/// <param name="logger">The logger interface.</param>
	public GoogleServiceAccount(
		Account account,
		Settings settings,
		ILogger<BackUpService> logger = null)
		: base(account, settings, logger)
	{
		googleDrive = new(Logger);
	}

	/// <summary>
	/// Report server folder information.
	/// </summary>
	/// <param name="serverFolder">The server folder to report on.</param>
	public void ReportServerFolderInformation(
		GoogleDriveFile serverFolder)
	{
		if (serverFolder == null)
		{
			Logger.Warning("server folder is null");
		}
		else
		{
			string message = string.Format(
				CultureInfo.InvariantCulture,
				"Checking server file {0} {1}",
				serverFolder.Id,
				serverFolder.Name);
			Logger.Information(message);

			if (serverFolder.Owners == null)
			{
				Logger.Warning("server folder owners null");
			}
			else
			{
				IList<Google.Apis.Drive.v3.Data.User> owners =
					serverFolder.Owners;

				string ownersInfo = "owners:";

				foreach (User user in owners)
				{
					string item = user.EmailAddress;
					ownersInfo += " " + item;
				}

				Logger.Information(ownersInfo);
			}

			if (serverFolder.Parents == null)
			{
				Logger.Warning("server folder parents is null");
			}
			else
			{
				IList<string> parents = serverFolder.Parents;

				string parentsInfo = "parents:";

				foreach (string item in parents)
				{
					parentsInfo += " " + item;
				}

				Logger.Information(parentsInfo);
			}

			if (serverFolder.OwnedByMe == true)
			{
				Logger.Information("File owned by me");
			}
			else if (serverFolder.Shared == true)
			{
				Logger.Information("File shared with me");
			}
			else
			{
				Logger.Information(
					"File is neither owned by or shared with me");
			}
		}
	}

	/// <summary>
	/// Authenticating to Google using a Service account
	/// Documentation:
	/// https://developers.google.com/accounts/docs/OAuth2#serviceaccount.
	/// </summary>
	/// <returns><c>true</c> if the Drive client was initialized, or
	/// <c>false</c> if setup failed and returned normally.</returns>
	public async Task<bool> Authorize()
	{
		bool authenticated = false;

		try
		{
			string accountsFile = GetServiceAccountJsonFile();

			authenticated = await googleDrive.Authorize(
				accountsFile).ConfigureAwait(false);
		}
		catch (Exception exception) when
			(exception is ArgumentException ||
			exception is FileNotFoundException)
		{
			Logger.Exception(exception);
		}

		return authenticated;
	}

	/// <summary>
	/// Main back up method.
	/// </summary>
	/// <returns>A task indicating completion.</returns>
	public async Task BackUp()
	{
		bool authenticated = await Authorize().ConfigureAwait(false);

		if (authenticated == true)
		{
			foreach (DriveMapping driveMapping in Account.DriveMappings)
			{
				await ProcessDriveMapping(driveMapping).ConfigureAwait(false);
			}
		}
	}

	/// <summary>
	/// Dispose method.
	/// </summary>
	public void Dispose()
	{
		Dispose(true);
		GC.SuppressFinalize(this);
	}

	/// <summary>
	/// Removes the abandoned folders.
	/// </summary>
	/// <param name="path">The path.</param>
	/// <param name="subDirectories">The sub directories.</param>
	/// <param name="driveMappings">The drive mappings.</param>
	/// <param name="serverFiles">The server files.</param>
	/// <param name="checkDriveMappings">Indicates whether or not to
	/// check the drive mappings.</param>
	/// <returns>The amount of files removed.</returns>
	public int RemoveAbandonedFolders(
		string path,
		IList<string> subDirectories,
		IList<string> driveMappings,
		IList<GoogleDriveFile> serverFiles,
		bool checkDriveMappings = false)
	{
		int removedFilesCount = 0;

		if (serverFiles != null)
		{
			foreach (GoogleDriveFile file in serverFiles)
			{
				bool removed = RemoveAbandonedFolder(
					file,
					path,
					subDirectories,
					driveMappings,
					checkDriveMappings);

				if (removed == true)
				{
					removedFilesCount++;
				}
			}
		}

		return removedFilesCount;
	}

	/// <summary>
	/// Finds a credential file without reading its contents.
	/// </summary>
	/// <param name="directory">The credential directory.</param>
	/// <param name="fileName">The credential filename.</param>
	/// <returns>The existing file path, or null.</returns>
	internal static string FindCredentialFile(
		string directory, string fileName)
	{
		string result = null;

		string path = Path.Combine(directory, fileName);
		bool exists = System.IO.File.Exists(path);

		if (exists == true)
		{
			result = path;
		}

		return result;
	}

	/// <summary>
	/// Synchronizes the specified local directory with its corresponding Google
	/// Drive folder based on the provided drive mapping configuration.
	/// </summary>
	/// <remarks>This method reads the destination folder's contents and backs
	/// up local files and directories to Google Drive. Exclusions and the
	/// abandoned-item policy control which remote items are retained or
	/// removed. A missing local directory is reported instead of backed up.
	/// Exceptions covered by the method's catch filter are logged without being
	/// propagated to the caller.</remarks>
	/// <param name="driveMapping">The drive mapping configuration that
	/// specifies the Google Drive parent folder ID, the local path to
	/// synchronize, and any file or directory exclusions to apply during
	/// processing. Cannot be null.</param>
	/// <returns>A task that represents the asynchronous operation of
	/// processing the drive mapping.</returns>
	internal async Task ProcessDriveMapping(DriveMapping driveMapping)
	{
		try
		{
			string driveParentFolderId = driveMapping.DriveParentFolderId;

			string path =
				TraversalContext.NormalizePath(driveMapping.LocalPath);

			string message =
				$"Checking: \"{path}\" with Parent Id: {driveParentFolderId}";
			Logger.Information(message);

			bool exists = Directory.Exists(path);

			if (exists == false)
			{
				await WarnDirectoryMissing(path, driveParentFolderId).
					ConfigureAwait(false);
			}
			else
			{
				driveMapping.ExpandExcludes();

				List<string> globalExcludes = [.. Settings.GlobalExcludes];

				traversalContext = new TraversalContext(
					globalExcludes,
					driveMapping.Excludes);

				ICollection<Exclude> expandedExcludes =
					traversalContext.ExpandGlobalExcludes(path);

#if REVIEW
			await RemoveAbandonedSiblingFolders(
				path,
				driveParentFolderId,
				driveMapping.Excludes,
				Account.CheckDriveMappings).ConfigureAwait(false);
#endif

				IList<GoogleDriveFile> serverFiles =
					await googleDrive.GetFilesAsync(
						driveParentFolderId, false).ConfigureAwait(false);

				await BackUp(
					driveParentFolderId,
					path,
					serverFiles,
					driveMapping.Excludes).ConfigureAwait(false);
			}
		}
		catch (Exception exception) when
			(exception is ArgumentException ||
			exception is ArgumentNullException ||
			exception is DirectoryNotFoundException ||
			exception is FileNotFoundException ||
			exception is Google.GoogleApiException ||
			exception is IndexOutOfRangeException ||
			exception is InvalidOperationException ||
			exception is NullReferenceException ||
			exception is IOException ||
			exception is PathTooLongException ||
			exception is System.Net.Http.HttpRequestException ||
			exception is System.Net.Sockets.SocketException ||
			exception is System.Security.SecurityException ||
			exception is TargetException ||
			exception is TaskCanceledException ||
			exception is UnauthorizedAccessException)
		{
			Logger.Exception(exception);
		}
	}

	/// <summary>
	/// Back up with drive mapping.
	/// </summary>
	/// <param name="driveMapping">The drive mapping.</param>
	/// <returns>A task object.</returns>
	protected async Task BackUp(DriveMapping driveMapping)
	{
		if (driveMapping != null)
		{
			string driveParentFolderId = driveMapping.DriveParentFolderId;

			string path =
				Environment.ExpandEnvironmentVariables(driveMapping.LocalPath);
			path = Path.GetFullPath(path);

			driveMapping.ExpandExcludes();

			string message = string.Format(
				CultureInfo.InvariantCulture,
				"Checking: \"{0}\" with Parent Id: {1}",
				path,
				driveParentFolderId);
			Logger.Information(message);

			IList<GoogleDriveFile> serverFiles =
				await googleDrive.GetFilesAsync(
					driveParentFolderId, false).ConfigureAwait(false);

			await BackUp(
				driveParentFolderId,
				path,
				serverFiles,
				driveMapping.Excludes).ConfigureAwait(false);
		}
	}

	/// <summary>
	/// Back up files method.
	/// </summary>
	/// <param name="driveParentId">The drive parent id.</param>
	/// <param name="path">The path to back up.</param>
	/// <param name="serverFiles">The list of server files.</param>
	/// <param name="excludes">The collection of excludes.</param>
	protected void BackUpFiles(
		string driveParentId,
		string path,
		IList<GoogleDriveFile> serverFiles,
		ICollection<Exclude> excludes)
	{
		DirectoryInfo directoryInfo = new(path);

		FileInfo[] files = directoryInfo.GetFiles();

		if (IgnoreAbandoned == false)
		{
			RemoveAbandonedFiles(files, serverFiles);
		}

		foreach (FileInfo file in files)
		{
			BackUpFile(driveParentId, file, serverFiles, excludes);
		}
	}

	/// <summary>
	/// Dispose method.
	/// </summary>
	/// <param name="disposing">Indicates currently disposing.</param>
	protected virtual void Dispose(bool disposing)
	{
		if (disposing)
		{
			googleDrive?.Dispose();
			googleDrive = null;
		}
	}

	/// <summary>
	/// Remove abandoned files method.
	/// </summary>
	/// <param name="files">The files to back up.</param>
	/// <param name="serverFiles">The list of server files.</param>
	protected void RemoveAbandonedFiles(
		FileInfo[] files,
		IList<GoogleDriveFile> serverFiles)
	{
		if (serverFiles != null)
		{
			foreach (GoogleDriveFile serverFile in serverFiles)
			{
				try
				{
					if (!serverFile.MimeType.Equals(
						"application/vnd.google-apps.folder",
						StringComparison.Ordinal))
					{
						string serverFileName = serverFile.Name;

						bool exists = files.Any(
							element => element.Name.Equals(
								serverFileName,
								StringComparison.Ordinal));

						if (exists == false)
						{
							googleDrive.Delete(serverFile);
						}
					}
				}
				catch (Google.GoogleApiException exception)
				{
					Logger.Exception(exception);
				}
			}
		}
	}

	/// <summary>
	/// Remove excluded items method.
	/// </summary>
	/// <param name="parentPath">The parent path.</param>
	/// <param name="serverFiles">The list of server files.</param>
	/// <param name="excludes">The collection of excludes.</param>
	protected void RemoveExcludedItems(
		string parentPath,
		IList<GoogleDriveFile> serverFiles,
		ICollection<Exclude> excludes)
	{
		if (!string.IsNullOrWhiteSpace(parentPath) &&
			serverFiles != null &&
			excludes != null)
		{
			foreach (GoogleDriveFile serverFile in serverFiles)
			{
				foreach (Exclude exclude in excludes)
				{
					if (exclude.KeepOnRemote == false)
					{
						string name = Path.GetFileName(exclude.Path);
						string path = Path.GetDirectoryName(exclude.Path);

						if (serverFile.Name.Equals(
							name, StringComparison.OrdinalIgnoreCase) &&
							parentPath.Equals(
								path, StringComparison.OrdinalIgnoreCase))
						{
							googleDrive.Delete(serverFile);
						}
					}
				}
			}
		}
	}

	[System.Diagnostics.CodeAnalysis.SuppressMessage(
		"Roslynator",
		"RCS1212:Remove redundant assignment",
		Justification = "The current pattern is more maintainable.")]
	private static string GetNormalizedPath(string path)
	{
		path = path.Replace("\\", "/", StringComparison.OrdinalIgnoreCase);

		return path;
	}

	private async Task BackUp(
		string driveParentId,
		string path,
		IList<GoogleDriveFile> serverFiles,
		ICollection<Exclude> excludes)
	{
		try
		{
			bool isQualified = Path.IsPathFullyQualified(path);

			if (isQualified == false)
			{
				Logger.Warning("IsPathFullyQualified is false");
			}

			path = TraversalContext.NormalizePath(path);

			if (path != null)
			{
				bool processFolder = ShouldProcessItem(path, excludes);

				if (processFolder == true)
				{
					GoogleDriveFile serverFolder = googleDrive.GetServerFolder(
							driveParentId, path, serverFiles);

					IList<GoogleDriveFile> thisServerFiles =
						await googleDrive.GetFilesAsync(
							serverFolder.Id, false).ConfigureAwait(false);

					ICollection<Exclude> expandedExcludes =
						traversalContext.ExpandGlobalExcludes(path);

					RemoveExcludedItems(
						path, thisServerFiles, expandedExcludes);

					bool exists = Directory.Exists(path);

					if (exists == true)
					{
						string[] subDirectories = Directory.GetDirectories(path);
						List<string> paths = [.. subDirectories];

						if (IgnoreAbandoned == false)
						{
							RemoveAbandonedFolders(
								path, paths, null, thisServerFiles);
						}

						DirectoryInfo directoryInfo = new(path);

						foreach (string subDirectory in subDirectories)
						{
							await BackUp(
								serverFolder.Id,
								subDirectory,
								thisServerFiles,
								expandedExcludes).ConfigureAwait(false);
						}

						BackUpFiles(
							serverFolder.Id, path, thisServerFiles, excludes);
					}
				}
			}
		}
		catch (Exception exception) when
			(exception is ArgumentException ||
			exception is ArgumentNullException ||
			exception is DirectoryNotFoundException ||
			exception is FileNotFoundException ||
			exception is Google.GoogleApiException ||
			exception is IndexOutOfRangeException ||
			exception is InvalidOperationException ||
			exception is NullReferenceException ||
			exception is IOException ||
			exception is PathTooLongException ||
			exception is System.Net.Http.HttpRequestException ||
			exception is System.Net.Sockets.SocketException ||
			exception is System.Security.SecurityException ||
			exception is TargetException ||
			exception is TaskCanceledException ||
			exception is UnauthorizedAccessException)
		{
			Logger.Exception(exception);
		}
	}

	private void BackUpFile(
		string driveParentId,
		FileInfo file,
		IList<GoogleDriveFile> serverFiles,
		ICollection<Exclude> excludes)
	{
		try
		{
			bool checkFile = ShouldProcessItem(file.FullName, excludes);

			if (checkFile == true)
			{
				string fileName = GoogleDrive.SanitizeFileName(file.FullName);
				string message = $"Checking: {fileName}";

				Logger.Information(message);

				GoogleDriveFile serverFile =
					GoogleDrive.GetFileInList(serverFiles, file.Name);

				Upload(driveParentId, file, serverFile);
			}
			else
			{
				bool remove = ShouldRemoveItem(file.FullName, excludes);

				string message = string.Format(
					CultureInfo.InvariantCulture,
					"Excluding file from Server: {0}",
					file.FullName);

				if (remove == true)
				{
					message = string.Format(
						CultureInfo.InvariantCulture,
						"Excluding amd Removing file from Server: {0}",
						file.FullName);
				}

				Logger.Information(message);

				if (remove == true)
				{
					RemoveExcludedFile(file, serverFiles);
				}
			}
		}
		catch (Exception exception) when
			(exception is ArgumentNullException ||
			exception is DirectoryNotFoundException ||
			exception is FileNotFoundException ||
			exception is FormatException ||
			exception is Google.GoogleApiException ||
			exception is IOException ||
			exception is NullReferenceException ||
			exception is IndexOutOfRangeException ||
			exception is InvalidOperationException ||
			exception is UnauthorizedAccessException)
		{
			Logger.Exception(exception);
		}
	}

	private string GetServiceAccountJsonFile()
	{
		string serviceAccountJsonFile = null;

		try
		{
			string accountsPath = AccountsManager.DataPath;
			bool directoryExists = System.IO.Directory.Exists(accountsPath);

			if (directoryExists == true)
			{
				serviceAccountJsonFile = FindCredentialFile(
					accountsPath, Account.AccountIdentifier);
			}
		}
		catch (Exception exception) when
			(exception is ArgumentException ||
			exception is FileNotFoundException)
		{
			Logger.Exception(exception);
		}

		return serviceAccountJsonFile;
	}

	/// <summary>
	/// Checks a remote folder against local directories and drive mappings
	/// before calling the Drive deletion helper.
	/// </summary>
	/// <param name="file">The remote item to check.</param>
	/// <param name="path">The local parent directory path.</param>
	/// <param name="subDirectories">The local child directory paths.</param>
	/// <param name="driveMappings">The configured drive mapping paths.</param>
	/// <param name="checkDriveMappings">Whether to also check the folder
	/// against the configured drive mappings.</param>
	/// <returns><c>true</c> if the deletion helper returned normally. The
	/// helper can skip deletion for an item the account does not own. The
	/// result is <c>false</c> if no deletion was requested or the helper
	/// raised an API error.</returns>
	private bool RemoveAbandonedFolder(
		GoogleDriveFile file,
		string path,
		IList<string> subDirectories,
		IList<string> driveMappings,
		bool checkDriveMappings = false)
	{
		bool removed = false;

		try
		{
			if (file.MimeType.Equals(
				"application/vnd.google-apps.folder",
				StringComparison.Ordinal))
			{
				string folderPath = Path.Combine(path, file.Name);

				bool exists = subDirectories.Any(element => element.Equals(
						folderPath, StringComparison.Ordinal));

				if (exists == false)
				{
					googleDrive.Delete(file);
					removed = true;
				}

				if (removed == false && checkDriveMappings == true)
				{
					path = GetNormalizedPath(path);
					folderPath = path + "/" + file.Name;

					exists = driveMappings.Any(element => element.Equals(
						folderPath, StringComparison.Ordinal));

					if (exists == false)
					{
						googleDrive.Delete(file);
						removed = true;
					}
				}
			}
		}
		catch (Google.GoogleApiException exception)
		{
			Logger.Exception(exception);
		}

		return removed;
	}

	private async Task<int> RemoveAbandonedSiblingFolders(
		string path,
		string driveParentFolderId,
		bool checkDriveMappings)
	{
		IList<GoogleDriveFile> serverFiles =
			await googleDrive.GetFilesAsync(
				driveParentFolderId, true).ConfigureAwait(false);

		DirectoryInfo parentDirectory = Directory.GetParent(path);

		string[] subDirectories =
			Directory.GetDirectories(parentDirectory.FullName);
		List<string> paths = [.. subDirectories];
		IList<string> driveMappingPaths = Account.DriveMappingPaths;

		int removed = RemoveAbandonedFolders(
			parentDirectory.FullName,
			paths,
			driveMappingPaths,
			serverFiles,
			checkDriveMappings);

		return removed;
	}

	private void RemoveExcludedFile(
		FileInfo file, IList<GoogleDriveFile> serverFiles)
	{
		foreach (GoogleDriveFile serverFile in serverFiles)
		{
			try
			{
				if (!serverFile.MimeType.Equals(
					"application/vnd.google-apps.folder",
					StringComparison.Ordinal))
				{
					string serverFileName = serverFile.Name;

					if (serverFileName.Equals(
						file.Name, StringComparison.Ordinal))
					{
						googleDrive.Delete(serverFile);
						break;
					}
				}
			}
			catch (Google.GoogleApiException exception)
			{
				Logger.Exception(exception);
			}
		}
	}

	private void Upload(
		string driveParentId,
		FileInfo file,
		GoogleDriveFile serverFile)
	{
		if (serverFile == null)
		{
			googleDrive.Upload(driveParentId, file.FullName, null);
		}
		else if (serverFile.ModifiedTimeDateTimeOffset < file.LastWriteTime)
		{
			// local file is newer
			googleDrive.Upload(driveParentId, file.FullName, serverFile.Id);
		}
	}

	private async Task WarnDirectoryMissing(
		string path, string driveParentFolderId)
	{
		string message =
			$"Drive Mapping with \"{path}\" and " +
			$"Parent Id: {driveParentFolderId} does not exist";
		Logger.Warning(message);

		string directoryName = Path.GetFileName(path);
		const string mimeType = "application/vnd.google-apps.folder";

		string itemId = await googleDrive.DoesDriveItemExist(
			driveParentFolderId, directoryName, mimeType).
			ConfigureAwait(false);

		if (itemId != null)
		{
			message = $"Folder {directoryName} exists on server with " +
				$"Id: {itemId}";
			Logger.Warning(message);
		}
	}
}
