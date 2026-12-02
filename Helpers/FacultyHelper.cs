namespace StudentProjectPapers.Helpers
{
    public static class FacultyHelper
    {
        /// <summary>
        /// Returns the set of faculties a user with the given home faculty can access.
        /// Every faculty (BIT, BCS, BBA, MCS, Master) is separate and sees only its own
        /// department's projects and documents.
        /// </summary>
        public static string[] GetManagedFaculties(string? faculty)
        {
            if (string.IsNullOrEmpty(faculty))
                return Array.Empty<string>();

            return new[] { faculty };
        }
    }
}