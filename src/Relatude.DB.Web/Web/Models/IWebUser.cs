using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Relatude.DB.Web.Models {
    /// <summary>
    /// A person known to the site. <see cref="ISystemUser"/> carries only the authentication-facing
    /// bits (user type, group memberships), so everything that identifies a human lives here:
    /// an address to reach them at and a name to call them by.
    /// <para>
    /// <see cref="Email"/> is unique across all users and kept as it was written (only
    /// <see cref="Username"/> is lower-cased on write), so look one up lower-cased and then as typed.
    /// An empty address is exempt from the uniqueness rule, so users who never supply one are fine.
    /// </para>
    /// <para>
    /// A user signs in with <see cref="Username"/> or <see cref="Email"/> and <see cref="Password"/>, which the
    /// store keeps as an Argon2id hash and never sends out of the server: check one with
    /// <c>user.Password.Verify(typed)</c>.
    /// </para>
    /// </summary>
    // the id the engine derived from the full name, pinned so a rename or move keeps the data
    [Node(Id = "f4c85888-2fa4-85f8-545b-c15ececaacd2", Icon = "fluent-color:person-24", Title = "User")]
    [FormerName("Relatude.DB.CMS.Models.ICMSUser")]
    // what to call the user is its Name (IName, through ISystemUser); it was a Name of the user's own, stored under this id
    [FormerProperty("c8126777-9d1b-a475-5321-8de4fbbb7da9", nameof(IName.Name))]
    public interface IWebUser : ISystemUser {
        /// <summary>The user's email address, lower-cased on write and unique across all users.
        /// Users with no address are exempt, so the constraint does not stop you creating them.</summary>
        [StringProperty(Indexed = true, UniqueValues = true, IgnoreDuplicateEmptyValues = true, MaxLength = 320)]
        public string Email { get; set; }

        /// <summary>What the user signs in with besides the email address: trimmed and lower-cased on write, and
        /// unique across all users. Users with none are exempt, as with <see cref="Email"/>.</summary>
        [StringProperty(Indexed = true, UniqueValues = true, IgnoreDuplicateEmptyValues = true, MaxLength = 100, Trim = true, CaseTransform = CaseTransform.ToLowerCase)]
        public string Username { get; set; }

        /// <summary>The user's password: hashed when set (<see cref="PasswordValue.SetPassword"/>), at least 8
        /// characters, and checked with <see cref="PasswordValue.Verify"/>. A site can change the rules in the
        /// datamodel editor.</summary>
        [PasswordProperty]
        public PasswordValue Password { get; set; }

        /// <summary>Lets the user sign in to Relatude.CMS with Relatude Cloud (Microsoft, Google or a passkey at
        /// services.relatude.com), as the user whose <see cref="Email"/> that proves, when the CMS settings allow it
        /// (<c>CmsSettings.SignIn</c>). Off by default.</summary>
        [BooleanProperty]
        public bool AllowCloudSignIn { get; set; }

        /// <summary>Lets the user sign in to an editing system on the site, such as Relatude.CMS, which refuses users
        /// without it but administrators. Off by default, so members a site signs in are kept out of it. Only an
        /// administrator may change it (its write access is the administrators' group).</summary>
        [BooleanProperty(Title = "Access to the CMS", WriteAccess = "FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF")]
        public bool AccessToCMS { get; set; }

        [StringProperty(Indexed = true, MaxLength = 200)]
        public string Forename { get; set; }

        [StringProperty(Indexed = true, MaxLength = 200)]
        public string Surname { get; set; }

        [StringProperty(Indexed = true, MaxLength = 200)]
        public string Company { get; set; }

        [StringProperty(MaxLength = 200)]
        public string JobTitle { get; set; }

        [StringProperty(MaxLength = 50, UniqueValues = true, Indexed =true, IgnoreDuplicateEmptyValues=true)]
        public string Mobile { get; set; }

        /// <summary>Preferred culture for content and correspondence, e.g. "nb-NO". Empty means
        /// "no preference" - the caller falls back to the site or request culture.</summary>
        [StringProperty(Indexed = true, MaxLength = 20)]
        public string CultureCode { get; set; }

        /// <summary>System metadata: created and changed timestamps, revision, display name.
        /// Read it; the store owns it.</summary>
        public NodeMeta Meta { get; }
    }
}
