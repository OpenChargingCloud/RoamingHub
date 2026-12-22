/*
 * Copyright (c) 2014-2026 GraphDefined GmbH <achim.friedland@graphdefined.com>
 * This file is part of RoamingHub <https://github.com/OpenChargingCloud/RoamingHub>
 *
 * Licensed under the Affero GPL license, Version 3.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.gnu.org/licenses/agpl.html
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

#region Usings

using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

using Newtonsoft.Json.Linq;

using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;

using org.GraphDefined.Vanaheimr.Illias;

using cloud.charging.open.protocols.WWCP.POI;
using org.GraphDefined.Vanaheimr.COSE;

#endregion

namespace cloud.charging.open.RoamingHub
{

    /// <summary>
    /// The roaming network operator a hub is: made at its first start, with a signing key and an identity key
    /// of its own, and read back at every start after it. It operates every roaming network made here.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Below the directory of the configuration file, in "roamingNetworkOperator": "operator.json", the operator
    /// as every roaming network it operates embeds it, with the public halves of its keys; "signing-key.pem",
    /// the P-256 key signing its change sets and the commits of its roaming networks; "identity-key.pem", the
    /// P-521 key changing its keys and, for recovery, those of the other parties. The private keys never leave
    /// this directory, and only the account the hub runs as may read them.
    /// </para>
    /// <para>
    /// Who it is is said once, at the first start, by the section "roamingNetworkOperator" of the configuration
    /// file, {"@id", "name", "holder"}; without it, it is "RNO-" and the first eight hex digits of its identity key.
    /// What it says later is not read: every roaming network it operates names it already.
    /// </para>
    /// <para>
    /// Its keys name their holder, the organization this hub is: what the section says as "holder", its
    /// identification otherwise. So it is one a quorum counts by its name, once several organizations hold the keys
    /// of an operator together (SHAREHOLDERS.md). A hub made before, whose keys name none, is given one by
    /// <see cref="RoamingHub.NameNetworkOperatorHolder"/>: a key keeps its holder, so it gets new keys.
    /// </para>
    /// <para>
    /// Its keys are replaced in every roaming network it operates, see <see cref="RoamingHub.RotateNetworkOperatorKeyEverywhere"/>.
    /// A key a roaming network still names after that - one the replacement did not reach - is kept beside the
    /// current one, as "signing-key-" or "identity-key-" and the first 16 hex digits of its identification, and
    /// signs for that roaming network until it names the new one as well: every private key of the directory is
    /// held, and a roaming network is signed for with the one it names. The current keys are those operator.json
    /// names.
    /// </para>
    /// <para>
    /// Its identity key is replaced in two changes of every roaming network that names it (SHAREHOLDERS.md): the
    /// new one next to the old one first, then the old one out. In between, the new one is its next identity key,
    /// kept in "identity-key-next.pem": a roaming network that names it already is signed for with it, the others
    /// with the current one, which it becomes once none names the old one any more.
    /// </para>
    /// </remarks>
    public sealed class HubRoamingNetworkOperator
    {

        #region Data

        /// <summary>
        /// The directory of the operator, below the directory of the configuration file.
        /// </summary>
        public const String  DirectoryName          = "roamingNetworkOperator";

        /// <summary>
        /// The operator, as its roaming networks embed it.
        /// </summary>
        public const String  OperatorFileName       = "operator.json";

        /// <summary>
        /// The current private P-256 key signing its change sets and commits.
        /// </summary>
        public const String  SigningKeyFileName     = "signing-key.pem";

        /// <summary>
        /// The current private P-521 key changing keys.
        /// </summary>
        public const String  IdentityKeyFileName    = "identity-key.pem";

        /// <summary>
        /// The private P-521 key that is to be the current one, while the roaming networks get to name it.
        /// </summary>
        public const String  NextIdentityKeyFileName  = "identity-key-next.pem";

        /// <summary>
        /// The section of the configuration file that says who it is, at the first start.
        /// </summary>
        public const String  ConfigurationSection   = "roamingNetworkOperator";

        private readonly Lock  keysLock = new ();

        /// <summary>
        /// Every private key held, by the identification of its public half, with the file it is kept in.
        /// </summary>
        private readonly Dictionary<String, (ECPrivateKeyParameters Key, String Path)>  signingKeys   = [];
        private readonly Dictionary<String, (ECPrivateKeyParameters Key, String Path)>  identityKeys  = [];

        private RoamingNetworkOperator networkOperator;

        /// <summary>
        /// The identity key that is to be the current one, held already, while the roaming networks get to name it.
        /// </summary>
        private String? nextIdentityKeyId;

        #endregion

        #region Properties

        /// <summary>
        /// The operator, as every roaming network made from now on embeds it: with the public halves of its current keys.
        /// </summary>
        public RoamingNetworkOperator  Operator
        {
            get
            {
                lock (keysLock)
                    return networkOperator;
            }
        }

        /// <summary>
        /// Where it is kept.
        /// </summary>
        public String                  Directory      { get; }

        /// <summary>
        /// Whether it was made now, at this start, rather than read.
        /// </summary>
        public Boolean                 IsNew          { get; }

        /// <summary>
        /// The public half of its current signing key.
        /// </summary>
        public POIPublicKey            SigningKey
            => CurrentKey(POIKeyKind.Signing);

        /// <summary>
        /// The public half of its current identity key.
        /// </summary>
        public POIPublicKey            IdentityKey
            => CurrentKey(POIKeyKind.Identity);

        /// <summary>
        /// Who holds its current keys, as they name it: the organization this hub is. Null where they name none, as
        /// those of a hub made before they did.
        /// </summary>
        public String?                 Holder
            => IdentityKey.Holder;

        /// <summary>
        /// The public half of its next identity key, naming the same holder: the one that is to replace the current
        /// one, while the roaming networks get to name it. Null while none is replaced.
        /// </summary>
        public POIPublicKey?           NextIdentityKey
        {
            get
            {
                lock (keysLock)
                    return nextIdentityKeyId is String keyId && identityKeys.TryGetValue(keyId, out var held)
                               ? POIPublicKey.From(held.Key, Holder: Holder)
                               : null;
            }
        }

        /// <summary>
        /// The identifications of the keys held besides the current ones: those a roaming network still names.
        /// </summary>
        public IReadOnlyList<String>   KeptKeyIds
        {
            get
            {
                lock (keysLock)
                {
                    var current = new[] { CurrentKeyId(POIKeyKind.Signing), CurrentKeyId(POIKeyKind.Identity), nextIdentityKeyId };
                    return [ .. signingKeys.Keys.Concat(identityKeys.Keys).Where(keyId => !current.Contains(keyId)).Order(StringComparer.Ordinal) ];
                }
            }
        }

        /// <summary>
        /// Its identification, which never changes.
        /// </summary>
        public RoamingNetworkOperator_Id  Id
            => Operator.Id;

        #endregion

        #region Constructor(s)

        private HubRoamingNetworkOperator(RoamingNetworkOperator  Operator,
                                          String                  Directory,
                                          Boolean                 IsNew)
        {

            this.networkOperator  = Operator;
            this.Directory        = Directory;
            this.IsNew            = IsNew;

        }

        #endregion


        #region (static) OpenOrCreate(Directory, Configuration = null, Now = null, Complain = null)

        /// <summary>
        /// The operator kept in the given directory, or, at the first start, a new one with new keys, kept there
        /// from now on.
        /// </summary>
        /// <param name="Directory">Where it is kept.</param>
        /// <param name="Configuration">What the configuration file says of it, read only when it is made.</param>
        /// <param name="Now">When it is made.</param>
        /// <param name="Complain">Told where the directory could not be made its owner's alone.</param>
        /// <exception cref="InvalidOperationException">What is kept is incomplete or does not fit together.</exception>
        public static HubRoamingNetworkOperator OpenOrCreate(String           Directory,
                                                             JObject?         Configuration   = null,
                                                             DateTimeOffset?  Now             = null,
                                                             Action<String>?  Complain        = null)
        {

            // The private halves of the operator's keys are kept here: whoever can read them signs as the operator
            // of every roaming network this hub runs. Its owner's alone at every start, so that a directory an older
            // version left open to the other users of the machine is taken back - see OwnerOnly.
            protocols.WWCP.Node.OwnerOnly.Directory(Directory, Complain);

            var operatorPath     = Path.Combine(Directory, OperatorFileName);
            var signingKeyPath   = Path.Combine(Directory, SigningKeyFileName);
            var identityKeyPath  = Path.Combine(Directory, IdentityKeyFileName);

            #region Read back

            if (File.Exists(operatorPath))
            {

                if (!RoamingNetworkOperator.TryParse(JObject.Parse(File.ReadAllText(operatorPath)), out var stored, out var error))
                    throw new InvalidOperationException($"'{operatorPath}' is no roaming network operator: {error}");

                var read = new HubRoamingNetworkOperator(stored, Directory, false);

                read.ReadKeys();

                // Without its private keys, it can sign nothing any more; made again, it would be somebody else
                // than the one its roaming networks name.
                foreach (var kind in new[] { POIKeyKind.Signing, POIKeyKind.Identity })
                    if (read.CurrentKeyIdOrNull(kind) is null)
                        throw new InvalidOperationException($"The {KindText(kind)} key of the roaming network operator '{stored.Id}' its '{OperatorFileName}' names is missing " +
                                                            $"from '{Directory}': this hub can not sign as that operator without it. Restore it from a copy; " +
                                                             "a new key would be none its roaming networks know.");

                return read;

            }

            #endregion

            #region The first start: made now

            // Keys left by a first start that ended before it wrote the operator are taken; none are replaced.
            var newSigningKey   = File.Exists(signingKeyPath)  ? ReadKey(signingKeyPath)  : WriteKey(signingKeyPath,  NewKey(COSECurve.P256));
            var newIdentityKey  = File.Exists(identityKeyPath) ? ReadKey(identityKeyPath) : WriteKey(identityKeyPath, NewKey(COSECurve.P521));

            var id              = Configuration?["@id"] is JValue { Type: JTokenType.String } configuredId &&
                                  RoamingNetworkOperator_Id.TryParse(configuredId.Value<String>()!, out var parsedId)
                                      ? parsedId
                                      : RoamingNetworkOperator_Id.Parse("RNO-" + POIPublicKey.From(newIdentityKey).Id[..8].ToUpperInvariant());

            // Its keys name their holder, the organization this hub is: as the configuration says, or as its operator.
            var holder          = Configuration?["holder"] is JValue { Type: JTokenType.String } configuredHolder &&
                                  IsHolderName(configuredHolder.Value<String>())
                                      ? configuredHolder.Value<String>()!
                                      : id.ToString();

            var identityKey     = POIPublicKey.From(newIdentityKey, Holder: holder);

            var name            = Configuration?["name"] switch {
                                      JValue  { Type: JTokenType.String } text  => I18NString.Create(Languages.en, text.Value<String>()!),
                                      JObject                             texts => I18NString.Parse(texts),
                                      _                                         => null
                                  };

            // Its signing key is named by its certificate, signed by its identity key.
            var made            = new RoamingNetworkOperator(id,
                                                             name,
                                                             IdentityKeys:            [ identityKey ],
                                                             SigningKeyCertificates:  [ RoamingNetworkSigningKeyCertificate.Create(newIdentityKey,
                                                                                                                                   COSEAlgorithm.ES512,
                                                                                                                                   id,
                                                                                                                                   POIPublicKey.From(newSigningKey, Holder: holder),
                                                                                                                                   Now ?? Timestamp.Now) ],
                                                             Created:                 Now ?? Timestamp.Now);

            // Written last: once it is there, the operator is complete.
            WriteOperator(operatorPath, made);

            var madeNow = new HubRoamingNetworkOperator(made, Directory, true);

            madeNow.signingKeys. Add(POIPublicKey.From(newSigningKey).Id, (newSigningKey,  signingKeyPath));
            madeNow.identityKeys.Add(identityKey.Id,                      (newIdentityKey, identityKeyPath));

            return madeNow;

            #endregion

        }

        #endregion

        #region Operates(RoamingNetwork)

        /// <summary>
        /// Whether this is the operator of the given roaming network: the one it names, with a signing key it names held here.
        /// </summary>
        public Boolean Operates(RoamingNetwork RoamingNetwork)

            => HeldKeyOf(RoamingNetwork, POIKeyKind.Signing) is not null;

        #endregion

        #region HeldKeyIdOf(RoamingNetwork, Kind)

        /// <summary>
        /// The identification of the key of the given kind held here that the operator of the given roaming network
        /// names, the current one where it names that; null where it names none, or is another operator.
        /// </summary>
        public String? HeldKeyIdOf(RoamingNetwork  RoamingNetwork,
                                   POIKeyKind      Kind)

            => HeldKeyOf(RoamingNetwork, Kind)?.KeyId;

        #endregion

        #region CoSignWith(KeyStatement, IdentityKeyId)

        /// <summary>
        /// The given key statement with the signature of the given identity key held here as well, whether the
        /// statement names it or not: an identity key it replaces signs the statement of the one replacing it, so
        /// that it follows the one before (SPECIFICATION.md of WWCP POI, section 8.6).
        /// </summary>
        /// <exception cref="InvalidOperationException">The identity key is not held here.</exception>
        internal RoamingNetworkKeyStatement CoSignWith(RoamingNetworkKeyStatement  KeyStatement,
                                                       String                      IdentityKeyId)
        {

            ECPrivateKeyParameters key;

            lock (keysLock)
                key = HeldKeys(POIKeyKind.Identity).TryGetValue(IdentityKeyId, out var held)
                          ? held.Key
                          : throw new InvalidOperationException($"The identity key '{IdentityKeyId}' is not held here, by the roaming network operator '{Id}'.");

            return KeyStatement.WithSignature(COSEKeyPair.NewES512(KeyPairOf(key)));

        }

        #endregion

        #region Sign(RoamingNetwork, ChangeSet, Kind = Signing)

        /// <summary>
        /// The given change set of the given roaming network, signed with the key of the given kind held here that the
        /// network names: the signing key for data, the identity key for changes of identity keys.
        /// </summary>
        /// <exception cref="InvalidOperationException">The roaming network names no such key held here.</exception>
        public RoamingNetworkChangeSet Sign(RoamingNetwork           RoamingNetwork,
                                            RoamingNetworkChangeSet  ChangeSet,
                                            POIKeyKind               Kind   = POIKeyKind.Signing)
        {

            var (key, keyId) = HeldKeyOf(RoamingNetwork, Kind)
                                   ?? throw new InvalidOperationException($"The roaming network '{RoamingNetwork.Id}' names no {KindText(Kind)} key of the roaming network operator '{Id}' held here.");

            return ChangeSet.Sign(key, keyId, Kind == POIKeyKind.Signing ? COSEAlgorithm.ES256 : COSEAlgorithm.ES512);

        }

        #endregion

        #region ProveIdentityKey(ChangeSet, IdentityKey)

        /// <summary>
        /// The given change set, signed with the given new identity key held here (SPECIFICATION.md of WWCP POI, section
        /// 4.1): every identity key a change set enters anew signs it, as the proof that its party holds it.
        /// </summary>
        /// <exception cref="InvalidOperationException">The identity key is not held here.</exception>
        public RoamingNetworkChangeSet ProveIdentityKey(RoamingNetworkChangeSet  ChangeSet,
                                                        POIPublicKey             IdentityKey)
        {

            ECPrivateKeyParameters key;

            lock (keysLock)
                key = HeldKeys(POIKeyKind.Identity).TryGetValue(IdentityKey.Id, out var held)
                          ? held.Key
                          : throw new InvalidOperationException($"The identity key '{IdentityKey.Id}' is not held here, by the roaming network operator '{Id}'.");

            return ChangeSet.Sign(key, IdentityKey.Id, COSEAlgorithm.ES512);

        }

        #endregion

        #region CommitSigner(RoamingNetwork)

        /// <summary>
        /// What signs every commit this hub makes of the given roaming network: the signing key held here it names,
        /// in the role of the roaming network operator; null where it names none.
        /// </summary>
        public RoamingNetworkCommitSigner? CommitSigner(RoamingNetwork RoamingNetwork)

            => HeldKeyOf(RoamingNetwork, POIKeyKind.Signing) is (ECPrivateKeyParameters key, String keyId)
                   ? new RoamingNetworkCommitSigner(key,
                                                    keyId,
                                                    COSEAlgorithm.ES256,
                                                    RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator,
                                                    Id.ToString())
                   : null;

        #endregion

        #region (internal) CommitSignerOf(SigningKeyId)

        /// <summary>
        /// What signs commits with the given signing key held here, in the role of the roaming network operator: also
        /// one no roaming network names yet, as the commit that enters it is signed by it already. Null where it is not
        /// held here.
        /// </summary>
        /// <param name="SigningKeyId">A signing key.</param>
        /// <param name="Operator">The roaming network operator it signs for, where that is another one than this hub is: one it holds keys of with others.</param>
        internal RoamingNetworkCommitSigner? CommitSignerOf(String   SigningKeyId,
                                                            String?  Operator   = null)
        {

            lock (keysLock)
                return HeldKeys(POIKeyKind.Signing).TryGetValue(SigningKeyId, out var held)
                           ? new RoamingNetworkCommitSigner(held.Key,
                                                            SigningKeyId,
                                                            COSEAlgorithm.ES256,
                                                            RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator,
                                                            Operator ?? Id.ToString())
                           : null;

        }

        #endregion


        #region As a shareholder: IdentityKeyIdIn / SigningKeyIdIn / CommitSignerIn / CertifySigningKeyFor / StateKeysOf / CoSign / SignAsShareholder

        // The organization this hub is holds one voice among those who decide as a roaming network operator, its own
        // or another one's (SHAREHOLDERS.md): with the keys a roaming network names of it, its current ones where it
        // names none yet. What it signs so is asked for by somebody, never done by itself.

        /// <summary>
        /// This hub as a shareholder: its holder name with the given identity key and signing key held here, its
        /// current ones otherwise. Kept in here, as it holds the private halves.
        /// </summary>
        /// <exception cref="InvalidOperationException">Its keys name no holder, or a key is not held here.</exception>
        private RoamingShareholder Shareholder(String?  IdentityKeyId   = null,
                                               String?  SigningKeyId    = null)
        {

            lock (keysLock)
            {

                var holder    = Holder ?? throw new InvalidOperationException($"The keys of the roaming network operator '{Id}' name no holder: a shareholder is one by its name.");

                if (!HeldKeys(POIKeyKind.Identity).TryGetValue(IdentityKeyId ?? CurrentKeyId(POIKeyKind.Identity), out var identity))
                    throw new InvalidOperationException($"The identity key '{IdentityKeyId}' is not held here, by the roaming network operator '{Id}'.");

                if (!HeldKeys(POIKeyKind.Signing). TryGetValue(SigningKeyId  ?? CurrentKeyId(POIKeyKind.Signing),  out var signing))
                    throw new InvalidOperationException($"The signing key '{SigningKeyId}' is not held here, by the roaming network operator '{Id}'.");

                return new RoamingShareholder(holder,
                                              COSEKeyPair.NewES512(KeyPairOf(identity.Key)),
                                              COSEKeyPair.NewES256(KeyPairOf(signing. Key)));

            }

        }

        /// <summary>
        /// This hub as a shareholder of the operator of the given roaming network: with the keys held here it names,
        /// its current ones where it names none yet, or where no roaming network is given.
        /// </summary>
        private RoamingShareholder ShareholderIn(RoamingNetwork? RoamingNetwork)

            => RoamingNetwork is null
                   ? Shareholder()
                   : Shareholder(IdentityKeyIdIn(RoamingNetwork),
                                 SigningKeyIdIn (RoamingNetwork));

        private static AsymmetricCipherKeyPair KeyPairOf(ECPrivateKeyParameters Key)

            => new (new ECPublicKeyParameters(Key.Parameters.G.Multiply(Key.D).Normalize(), Key.Parameters), Key);

        /// <summary>
        /// The identification of the identity key held here that the operator of the given roaming network names,
        /// whoever that operator is: the next one where it names that, the current one otherwise; null where it
        /// names none.
        /// </summary>
        public String? IdentityKeyIdIn(RoamingNetwork RoamingNetwork)
        {

            if (RoamingNetwork.Operator is not RoamingNetworkOperator networkOperatorOfIt)
                return null;

            lock (keysLock)
                return PreferredOf(POIKeyKind.Identity, networkOperatorOfIt.IdentityKeys.Select(key => key.Id));

        }

        /// <summary>
        /// The identification of the identity key held here that signs the given key statement following the one of
        /// the given roaming network: one both name, as a key statement is signed by keys the one before names; one
        /// only the statement names where there is none, as of a hub asking to be admitted; null where it names none
        /// held here.
        /// </summary>
        public String? IdentityKeyIdFor(RoamingNetwork              RoamingNetwork,
                                        RoamingNetworkKeyStatement  KeyStatement)
        {

            var stated  = KeyStatement.IdentityKeys.Select(key => key.Id).ToArray();
            var named   = RoamingNetwork.Operator?.IdentityKeys.Select(key => key.Id).ToHashSet(StringComparer.Ordinal) ?? [];

            lock (keysLock)
                return PreferredOf(POIKeyKind.Identity, stated.Where(named.Contains))
                    ?? PreferredOf(POIKeyKind.Identity, stated);

        }

        /// <summary>
        /// The identification of the signing key held here that the operator of the given roaming network certifies,
        /// whoever that operator is, the current one where it names that; null where it certifies none.
        /// </summary>
        public String? SigningKeyIdIn(RoamingNetwork RoamingNetwork)
        {

            if (RoamingNetwork.Operator is not RoamingNetworkOperator networkOperatorOfIt)
                return null;

            lock (keysLock)
                return PreferredOf(POIKeyKind.Signing, networkOperatorOfIt.SigningKeys.Select(key => key.Id));

        }

        /// <summary>
        /// What signs a commit of the given roaming network as one of the holders of the keys of its operator, whoever
        /// that operator is: the signing key held here it certifies; null where it certifies none.
        /// </summary>
        public RoamingNetworkCommitSigner? CommitSignerIn(RoamingNetwork RoamingNetwork)
        {

            if (SigningKeyIdIn(RoamingNetwork) is not String keyId)
                return null;

            lock (keysLock)
                return new RoamingNetworkCommitSigner(HeldKeys(POIKeyKind.Signing)[keyId].Key,
                                                      keyId,
                                                      COSEAlgorithm.ES256,
                                                      RoamingNetworkCommitSignatureRoles.RoamingNetworkOperator,
                                                      RoamingNetwork.Operator!.Id.ToString());

        }

        /// <summary>
        /// The certificate of a signing key of this hub as one of the given roaming network operator, by one of its
        /// identity keys: what it hands to the others when it asks to hold the keys of that operator with them, or
        /// renews one of its keys.
        /// </summary>
        /// <param name="RoamingNetworkOperatorId">The roaming network operator.</param>
        /// <param name="Now">When it is signed.</param>
        /// <param name="IdentityKeyId">The identity key held here that signs it, the current one otherwise.</param>
        /// <param name="SigningKeyId">The signing key held here it certifies, the current one otherwise.</param>
        public RoamingNetworkSigningKeyCertificate CertifySigningKeyFor(RoamingNetworkOperator_Id  RoamingNetworkOperatorId,
                                                                        DateTimeOffset             Now,
                                                                        String?                    IdentityKeyId   = null,
                                                                        String?                    SigningKeyId    = null)

            => Shareholder(IdentityKeyId, SigningKeyId).CertifySigningKey(RoamingNetworkOperatorId, Now);

        /// <summary>
        /// A key statement of the given roaming network operator in the given roaming network, signed with an
        /// identity key of this hub as the first of its quorum: who holds its identity keys, and how many decide.
        /// </summary>
        /// <param name="RoamingNetworkId">The roaming network.</param>
        /// <param name="RoamingNetworkOperatorId">The roaming network operator.</param>
        /// <param name="IdentityKeys">The identity keys of all its holders, the one of this hub among them.</param>
        /// <param name="MinConsensus">How many of them decide.</param>
        /// <param name="Now">When it is signed.</param>
        /// <param name="Validity">How long it is valid.</param>
        /// <param name="IdentityKeyId">The identity key held here that signs it, the current one otherwise.</param>
        public RoamingNetworkKeyStatement StateKeysOf(RoamingNetwork_Id          RoamingNetworkId,
                                                      RoamingNetworkOperator_Id  RoamingNetworkOperatorId,
                                                      IEnumerable<POIPublicKey>  IdentityKeys,
                                                      Byte                       MinConsensus,
                                                      DateTimeOffset             Now,
                                                      TimeSpan                   Validity,
                                                      String?                    IdentityKeyId   = null)

            => Shareholder(IdentityKeyId).StateKeys(RoamingNetworkId,
                                                    RoamingNetworkOperatorId,
                                                    IdentityKeys,
                                                    MinConsensus,
                                                    Now,
                                                    Now + Validity);

        /// <summary>
        /// The given key statement with the signature of an identity key of this hub as well: the given one held
        /// here, the current one otherwise.
        /// </summary>
        public RoamingNetworkKeyStatement CoSign(RoamingNetworkKeyStatement  KeyStatement,
                                                 String?                     IdentityKeyId   = null)

            => Shareholder(IdentityKeyId).CoSign(KeyStatement);

        /// <summary>
        /// The given change set signed with a key of the given kind of this hub, as one of the holders of the keys
        /// of a roaming network operator, whoever that operator is: the one the given roaming network names, the
        /// current one where it names none yet.
        /// </summary>
        public RoamingNetworkChangeSet SignAsShareholder(RoamingNetworkChangeSet  ChangeSet,
                                                         POIKeyKind               Kind             = POIKeyKind.Signing,
                                                         RoamingNetwork?          RoamingNetwork   = null)

            => Kind == POIKeyKind.Signing
                   ? ShareholderIn(RoamingNetwork).SignWithSigningKey (ChangeSet)
                   : ShareholderIn(RoamingNetwork).SignWithIdentityKey(ChangeSet);

        /// <summary>
        /// The withdrawal of the given change set waiting for signatures, signed with the signing key of this hub the
        /// given roaming network names, as one of the holders of the keys of a roaming network operator that owns one
        /// of its changes.
        /// </summary>
        public RoamingNetworkChangeSetWithdrawal WithdrawAsShareholder(RoamingNetworkChangeSet  ChangeSet,
                                                                       DateTimeOffset           Now,
                                                                       RoamingNetwork?          RoamingNetwork   = null)
        {

            var shareholder = ShareholderIn(RoamingNetwork);

            return RoamingNetworkChangeSetWithdrawal.Create(ChangeSet,
                                                            shareholder.SigningKey.Private,
                                                            shareholder.SigningKeyId,
                                                            shareholder.SigningKey.Algorithm,
                                                            Now);

        }

        #endregion


        #region StateKeys(RoamingNetworkId, IdentityKeys, Now, Validity)

        /// <summary>
        /// The key statement of this operator in the given roaming network (SPECIFICATION.md of WWCP POI, section 8.6):
        /// the given identity keys, as the network names them or will, signed with one of them held here, the current one
        /// where they name it, valid from now for the given time. Null where they name none held here.
        /// </summary>
        /// <param name="RoamingNetworkId">The roaming network.</param>
        /// <param name="IdentityKeys">The identity keys of this operator the network names.</param>
        /// <param name="Now">When it is signed.</param>
        /// <param name="Validity">How long it is valid.</param>
        public RoamingNetworkKeyStatement? StateKeys(RoamingNetwork_Id          RoamingNetworkId,
                                                     IEnumerable<POIPublicKey>  IdentityKeys,
                                                     DateTimeOffset             Now,
                                                     TimeSpan                   Validity)
        {

            var identityKeys = IdentityKeys.ToArray();

            return HeldIdentityKeyOf(identityKeys) is ECPrivateKeyParameters key
                       ? RoamingNetworkKeyStatement.Create(key,
                                                           COSEAlgorithm.ES512,
                                                           1,
                                                           RoamingNetworkId,
                                                           Id,
                                                           identityKeys,
                                                           Now,
                                                           Now + Validity)
                       : null;

        }

        #endregion

        #region CertifySigningKeys(SigningKeys, IdentityKeys, Now)

        /// <summary>
        /// The certificates of the given signing keys of this operator (SPECIFICATION.md of WWCP POI, section 8.6), its
        /// signing keys in every roaming network it operates: each signed with one of the given identity keys held here,
        /// the current one where they name it. This hub holds all keys of its operator, so they are of one holder. Null
        /// where they name none held here.
        /// </summary>
        /// <param name="SigningKeys">The signing keys to certify.</param>
        /// <param name="IdentityKeys">The identity keys of this operator, as a network names them or will.</param>
        /// <param name="Now">When they are signed.</param>
        public IReadOnlyList<RoamingNetworkSigningKeyCertificate>? CertifySigningKeys(IEnumerable<POIPublicKey>  SigningKeys,
                                                                                      IEnumerable<POIPublicKey>  IdentityKeys,
                                                                                      DateTimeOffset             Now)

            => HeldIdentityKeyOf(IdentityKeys.ToArray()) is ECPrivateKeyParameters key
                   ? [ .. SigningKeys.Select(signingKey => RoamingNetworkSigningKeyCertificate.Create(key,
                                                                                                    COSEAlgorithm.ES512,
                                                                                                    Id,
                                                                                                    signingKey,
                                                                                                    Now)) ]
                   : null;

        #endregion

        #region (private) HeldIdentityKeyOf(IdentityKeys)

        /// <summary>
        /// The private key of one of the given identity keys held here, the next one where they name it, the current
        /// one otherwise, or null.
        /// </summary>
        private ECPrivateKeyParameters? HeldIdentityKeyOf(IReadOnlyCollection<POIPublicKey> IdentityKeys)
        {

            lock (keysLock)
                return PreferredOf(POIKeyKind.Identity, IdentityKeys.Select(identityKey => identityKey.Id)) is String keyId
                           ? HeldKeys(POIKeyKind.Identity)[keyId].Key
                           : null;

        }

        #endregion


        #region (static) IsHolderName(Text)

        /// <summary>
        /// Whether the given text names a holder of keys: nonempty, without white space around it.
        /// </summary>
        public static Boolean IsHolderName([NotNullWhen(true)] String? Text)

            => Text is not null && Text.Length > 0 && Text.Trim() == Text;

        #endregion

        #region (internal) MakeKey(Kind, Holder = null)

        /// <summary>
        /// A new key of the given kind, kept and held from now on beside the others, but not yet named by anybody.
        /// Written before any roaming network may name it. It names the given holder, the one of the current keys
        /// otherwise: a key replaced stays its holder's.
        /// </summary>
        internal POIPublicKey MakeKey(POIKeyKind  Kind,
                                      String?     Holder   = null)
        {

            var key        = NewKey(Kind == POIKeyKind.Signing ? COSECurve.P256 : COSECurve.P521);
            var publicKey  = POIPublicKey.From(key, Holder: Holder ?? this.Holder);
            var path       = KeptKeyPath(Kind, publicKey.Id);

            WriteKey(path, key);

            lock (keysLock)
                HeldKeys(Kind)[publicKey.Id] = (key, path);

            return publicKey;

        }

        #endregion

        #region (internal) MakeNextIdentityKey() / TakeNextIdentityKey(Now)

        /// <summary>
        /// The next identity key of this hub, naming the same holder: made now and kept beside the current one, or
        /// the one made before, while the roaming networks get to name it.
        /// </summary>
        internal POIPublicKey MakeNextIdentityKey()
        {

            lock (keysLock)
            {

                if (NextIdentityKey is POIPublicKey next)
                    return next;

                var key        = NewKey(COSECurve.P521);
                var publicKey  = POIPublicKey.From(key, Holder: Holder);
                var path       = Path.Combine(Directory, NextIdentityKeyFileName);

                WriteKey(path, key);

                identityKeys[publicKey.Id]  = (key, path);
                nextIdentityKeyId           = publicKey.Id;

                return publicKey;

            }

        }

        /// <summary>
        /// The next identity key the current one from now on, in the place of the one so far: named by operator.json,
        /// and so by every roaming network made from now on. Once no roaming network names the old one any more.
        /// </summary>
        internal void TakeNextIdentityKey(DateTimeOffset Now)
        {

            lock (keysLock)
            {

                if (NextIdentityKey is not POIPublicKey next)
                    return;

                ReplaceKey(POIKeyKind.Identity, CurrentKeyId(POIKeyKind.Identity), next, Now);

                nextIdentityKeyId = null;

            }

        }

        #endregion

        #region (internal) ReplaceKey(Kind, OldKeyId, NewKey, Now)

        /// <summary>
        /// The given new key the current one of its kind in the place of the old one: named by operator.json, and so by
        /// every roaming network made from now on.
        /// </summary>
        internal void ReplaceKey(POIKeyKind    Kind,
                                 String        OldKeyId,
                                 POIPublicKey  NewKey,
                                 DateTimeOffset Now)
        {

            lock (keysLock)
            {

                var keys          = (Kind == POIKeyKind.Signing ? networkOperator.SigningKeys : networkOperator.IdentityKeys).
                                        Where (key => key.Id != OldKeyId).
                                        Append(NewKey).
                                        OrderBy(key => key.Id, StringComparer.Ordinal).
                                        ToArray();

                var identityKeys  = Kind == POIKeyKind.Identity ? keys : [ .. networkOperator.IdentityKeys ];

                // Its signing keys are those of its certificates: the new one certified, or all anew by the new identity key.
                var certificates  = Kind == POIKeyKind.Signing
                                        ? networkOperator.SigningKeyCertificates.Where(certificate => certificate.SigningKey.Id != OldKeyId).
                                                                                 Concat(CertifySigningKeys([ NewKey ], identityKeys, Now) ?? [])
                                        : CertifySigningKeys(networkOperator.SigningKeys, identityKeys, Now) ?? [];

                var changes       = new Dictionary<String, JToken> {
                                        { RoamingNetworkOperator.PropertyKeys.SigningKeyCertificates, new JArray(certificates.Select(certificate => certificate.ToJSON(Embedded: true))) }
                                    };

                if (Kind == POIKeyKind.Identity)
                    changes[POIPartyKeys.IdentityKeysProperty] = new JArray(keys.Select(key => key.ToJSON(Embedded: true)));

                Change(changes, Now);

            }

        }

        #endregion

        #region (internal) ReplaceKeys(NewSigningKey, NewIdentityKey, Now)

        /// <summary>
        /// The given new keys the current ones in the place of both old ones, at once: named by operator.json, and so
        /// by every roaming network made from now on. At once, as an identity key certifies the signing keys of its
        /// own holder only: keys naming another holder come together.
        /// </summary>
        internal void ReplaceKeys(POIPublicKey    NewSigningKey,
                                  POIPublicKey    NewIdentityKey,
                                  DateTimeOffset  Now)
        {

            lock (keysLock)
            {

                var certificates = CertifySigningKeys([ NewSigningKey ], [ NewIdentityKey ], Now)
                                       ?? throw new InvalidOperationException($"The identity key '{NewIdentityKey.Id}' is not held here, by the roaming network operator '{Id}'.");

                Change(new Dictionary<String, JToken> {
                           { POIPartyKeys.IdentityKeysProperty,                            new JArray(NewIdentityKey.ToJSON(Embedded: true)) },
                           { RoamingNetworkOperator.PropertyKeys.SigningKeyCertificates,   new JArray(certificates.Select(certificate => certificate.ToJSON(Embedded: true))) }
                       },
                       Now);

            }

        }

        #endregion

        #region (internal) ChangeProperty(PropertyName, Value, Now)

        /// <summary>
        /// Change a property of the operator in operator.json, as every roaming network made from now on embeds it.
        /// </summary>
        internal void ChangeProperty(String          PropertyName,
                                     JToken          Value,
                                     DateTimeOffset  Now)
        {
            lock (keysLock)
                Change(new Dictionary<String, JToken> { { PropertyName, Value } }, Now);
        }

        #endregion

        #region (internal) ForgetKeysNoneNames(Kind, StillNamed)

        /// <summary>
        /// Forget every key of the given kind but the current one that none of the given key identifications names -
        /// those the roaming networks this operator operates still name: delete its file; none without them. The
        /// current key is kept in "signing-key.pem" or "identity-key.pem" afterwards, the others beside it.
        /// </summary>
        /// <returns>The identifications of the keys forgotten.</returns>
        internal IReadOnlyList<String> ForgetKeysNoneNames(POIKeyKind             Kind,
                                                           IReadOnlySet<String>?  StillNamed)
        {

            lock (keysLock)
            {

                var held       = HeldKeys(Kind);
                var currentId  = CurrentKeyId(Kind);
                var forgotten  = new List<String>();

                foreach (var (keyId, (_, path)) in held.ToArray())
                {
                    if (keyId != currentId && keyId != nextIdentityKeyId && StillNamed is not null && !StillNamed.Contains(keyId))
                    {
                        File.Delete(path);
                        held.Remove(keyId);
                        forgotten.Add(keyId);
                    }
                }

                // The current one in the file of the current one, every other one beside it.
                var canonical = Path.Combine(Directory, Kind == POIKeyKind.Signing ? SigningKeyFileName : IdentityKeyFileName);

                foreach (var (keyId, (key, path)) in held.ToArray())
                {
                    if (keyId != currentId && SamePath(path, canonical))
                    {
                        var aside = KeptKeyPath(Kind, keyId);
                        File.Move(path, aside, overwrite: true);
                        held[keyId] = (key, aside);
                    }
                }

                var (currentKey, currentPath) = held[currentId];

                if (!SamePath(currentPath, canonical))
                {
                    File.Move(currentPath, canonical, overwrite: true);
                    held[currentId] = (currentKey, canonical);
                }

                return forgotten;

            }

        }

        #endregion


        #region (private) HeldKeyOf(RoamingNetwork, Kind)

        private (ECPrivateKeyParameters Key, String KeyId)? HeldKeyOf(RoamingNetwork  RoamingNetwork,
                                                                      POIKeyKind      Kind)
        {

            if (RoamingNetwork.Operator is not RoamingNetworkOperator networkOperatorOfIt ||
                networkOperatorOfIt.Id != Id)
            {
                return null;
            }

            lock (keysLock)
                return PreferredOf(Kind,
                                   (Kind == POIKeyKind.Signing ? networkOperatorOfIt.SigningKeys : networkOperatorOfIt.IdentityKeys).
                                       Select(key => key.Id)) is String keyId
                           ? (HeldKeys(Kind)[keyId].Key, keyId)
                           : null;

        }

        #endregion

        #region (private) HeldKeys(Kind) / PreferredOf(Kind, Named) / CurrentKeyId(Kind) / CurrentKey(Kind)

        private Dictionary<String, (ECPrivateKeyParameters Key, String Path)> HeldKeys(POIKeyKind Kind)

            => Kind == POIKeyKind.Signing ? signingKeys : identityKeys;

        /// <summary>
        /// The key of the given kind held here among the given ones that signs: the next identity key where they name
        /// it, as it is the one that stays; the current key otherwise; any other one held where they name neither;
        /// null where none of them is held here. Locked by the caller.
        /// </summary>
        private String? PreferredOf(POIKeyKind           Kind,
                                    IEnumerable<String>  Named)
        {

            var held   = HeldKeys(Kind);
            var named  = Named.Where(held.ContainsKey).ToArray();

            if (named.Length == 0)
                return null;

            if (Kind == POIKeyKind.Identity && nextIdentityKeyId is String next && named.Contains(next))
                return next;

            return CurrentKeyIdOrNull(Kind) is String current && named.Contains(current)
                       ? current
                       : named[0];

        }

        /// <summary>
        /// The identification of the current key of the given kind: the first one operator.json names that is held here.
        /// </summary>
        private String? CurrentKeyIdOrNull(POIKeyKind Kind)
        {
            lock (keysLock)
                return (Kind == POIKeyKind.Signing ? networkOperator.SigningKeys : networkOperator.IdentityKeys).
                           Select(key => key.Id).
                           FirstOrDefault(HeldKeys(Kind).ContainsKey);
        }

        private String CurrentKeyId(POIKeyKind Kind)

            => CurrentKeyIdOrNull(Kind)
                   ?? throw new InvalidOperationException($"The roaming network operator '{Id}' holds none of the {KindText(Kind)} keys it names.");

        private POIPublicKey CurrentKey(POIKeyKind Kind)
        {
            lock (keysLock)
            {
                var keyId = CurrentKeyId(Kind);
                return (Kind == POIKeyKind.Signing ? networkOperator.SigningKeys : networkOperator.IdentityKeys).First(key => key.Id == keyId);
            }
        }

        #endregion

        #region (private) Change(Properties, Now)

        /// <summary>
        /// Change the given properties in operator.json at once, written in its place at once. Locked by the caller.
        /// </summary>
        private void Change(IReadOnlyDictionary<String, JToken>  Properties,
                            DateTimeOffset                       Now)
        {

            var json = networkOperator.ToJSON(Embedded: true);

            foreach (var (propertyName, value) in Properties)
                json[propertyName] = value;

            json["lastChange"]  = Now.ToISO8601();

            if (!RoamingNetworkOperator.TryParse(json, out var changed, out var error))
                throw new InvalidOperationException($"The roaming network operator '{Id}' can not be changed so: {error}");

            WriteOperator(Path.Combine(Directory, OperatorFileName), changed);

            networkOperator = changed;

        }

        #endregion

        #region (private) ReadKeys()

        /// <summary>
        /// Hold every private key of the directory: the current ones, and those kept beside them.
        /// </summary>
        private void ReadKeys()
        {

            foreach (var (kind, pattern) in new[] { (POIKeyKind.Signing, "signing-key*.pem"), (POIKeyKind.Identity, "identity-key*.pem") })
                foreach (var path in System.IO.Directory.GetFiles(Directory, pattern).Order(StringComparer.Ordinal))
                {

                    var key    = ReadKey(path);
                    var keyId  = POIPublicKey.From(key).Id;

                    HeldKeys(kind)[keyId] = (key, path);

                    if (String.Equals(Path.GetFileName(path), NextIdentityKeyFileName, StringComparison.OrdinalIgnoreCase))
                        nextIdentityKeyId = keyId;

                }

            // Taken as the current one already, when this hub ended before its file was put in its place.
            if (nextIdentityKeyId == CurrentKeyIdOrNull(POIKeyKind.Identity))
                nextIdentityKeyId = null;

        }

        #endregion

        #region (private) KeptKeyPath(Kind, KeyId) / KindText(Kind) / SamePath(Path1, Path2)

        private String KeptKeyPath(POIKeyKind  Kind,
                                   String      KeyId)

            => Path.Combine(Directory, $"{(Kind == POIKeyKind.Signing ? "signing-key" : "identity-key")}-{KeyId[..16]}.pem");

        private static String KindText(POIKeyKind Kind)

            => Kind == POIKeyKind.Signing ? "signing" : "identity";

        private static Boolean SamePath(String Path1, String Path2)

            => String.Equals(Path.GetFullPath(Path1), Path.GetFullPath(Path2), StringComparison.OrdinalIgnoreCase);

        #endregion

        #region (private static) NewKey(Curve)

        private static ECPrivateKeyParameters NewKey(COSECurve Curve)
        {
            var generator = new ECKeyPairGenerator();
            generator.Init(new ECKeyGenerationParameters(Curve.DomainParameters!, new SecureRandom()));
            return (ECPrivateKeyParameters) generator.GenerateKeyPair().Private;
        }

        #endregion

        #region (private static) WriteOperator(Path, Operator)

        /// <summary>
        /// Write the operator in the place of the file there: complete, or not at all.
        /// </summary>
        private static void WriteOperator(String                  Path,
                                          RoamingNetworkOperator  Operator)
        {
            var written = Path + ".tmp";
            File.WriteAllText(written, Operator.ToJSON(Embedded: true).ToString());
            File.Move(written, Path, overwrite: true);
        }

        #endregion

        #region (private static) WriteKey(Path, Key) / ReadKey(Path)

        /// <summary>
        /// Write the given private key as PKCS #8 PEM, readable only by its owner.
        /// </summary>
        private static ECPrivateKeyParameters WriteKey(String                  Path,
                                                       ECPrivateKeyParameters  Key)
        {

            File.WriteAllText(Path, new String(PemEncoding.Write("PRIVATE KEY", PrivateKeyInfoFactory.CreatePrivateKeyInfo(Key).GetEncoded())) + "\n");

            // A private key that the whole machine may read is one that the whole machine may sign with.
            protocols.WWCP.Node.OwnerOnly.File(Path);

            return Key;

        }

        /// <summary>
        /// Read a private key written by WriteKey().
        /// </summary>
        private static ECPrivateKeyParameters ReadKey(String Path)
        {

            var text = File.ReadAllText(Path);

            if (!PemEncoding.TryFind(text, out var fields))
                throw new InvalidOperationException($"'{Path}' holds no PEM.");

            return PrivateKeyFactory.CreateKey(Convert.FromBase64String(text[fields.Base64Data])) as ECPrivateKeyParameters
                       ?? throw new InvalidOperationException($"'{Path}' holds no elliptic curve private key.");

        }

        #endregion


        #region (override) ToString()

        public override String ToString()

            => $"the roaming network operator '{Id}', signing key {SigningKey.Id[..16]}…, identity key {IdentityKey.Id[..16]}…";

        #endregion

    }


    /// <summary>
    /// What became of a party or a manufacturer to be added to a roaming network.
    /// </summary>
    public enum RoamingNetworkPartyStatus
    {

        /// <summary>
        /// Added: committed, signed by this hub as the roaming network operator.
        /// </summary>
        Added,

        /// <summary>
        /// Not added yet: signed by this hub as the roaming network operator, its change set waits for the signatures of
        /// the identity keys of the party, as the proof that it holds them (SPECIFICATION.md of WWCP POI, sections 4.1 and
        /// 4.2), or of the other holders of the keys of the operator, and is committed once they came.
        /// </summary>
        Pending,

        /// <summary>
        /// Not added: what was asked for is no party or manufacturer this hub adds.
        /// </summary>
        Invalid,

        /// <summary>
        /// Not added: this hub serves no roaming network of that identification.
        /// </summary>
        UnknownRoamingNetwork,

        /// <summary>
        /// Not added: the roaming network is operated by another roaming network operator, who adds its parties.
        /// </summary>
        NotOperatedHere,

        /// <summary>
        /// Not added: the roaming network has a party or a manufacturer of that type and identification already.
        /// </summary>
        Exists,

        /// <summary>
        /// Not added: the history of the roaming network refused the commit.
        /// </summary>
        Refused

    }

    /// <summary>
    /// What became of a party or a manufacturer to be added, why, and the commit that added it.
    /// </summary>
    /// <param name="Status">What became of it.</param>
    /// <param name="Message">What to tell whoever asked for it.</param>
    /// <param name="Commit">The commit that added it.</param>
    public sealed record RoamingNetworkPartyAddition(RoamingNetworkPartyStatus  Status,
                                                     String                     Message,
                                                     RoamingNetworkCommit?      Commit      = null,
                                                     RoamingNetworkChangeSet?   ChangeSet   = null,
                                                     IReadOnlyList<String>?     Missing     = null)
    {

        /// <summary>
        /// Whether it was added.
        /// </summary>
        public Boolean Success
            => Status == RoamingNetworkPartyStatus.Added;

    }


    public partial class RoamingHub
    {

        #region Data

        /// <summary>
        /// The parties this hub adds to the roaming networks it operates: their entity type, by the segment the POI API
        /// lists them at below a roaming network, ~/RNs/{id}/CSOs and the others, which is the last segment of the path
        /// they are added at below /api/v1/poi as well.
        /// </summary>
        public static readonly IReadOnlyDictionary<String, String> PartyTypes = new Dictionary<String, String>(StringComparer.Ordinal) {
            { "CSOs",  nameof(ChargingStationOperator) },
            { "EMPs",  nameof(EMobilityProvider)       },
            { "GOs",   nameof(GridOperator)            },
            { "POs",   nameof(ParkingOperator)         },
            { "CSMs",  nameof(ChargingStationManufacturer) },
            { "EMMs",  nameof(EnergyMeterManufacturer)     },
            { "TSMs",  nameof(TransparencySoftwareManufacturer) },
            { "CABs",  nameof(ConformityAssessmentBody) },
            { "CLs",   nameof(CalibrationLaboratory) }
        };

        /// <summary>
        /// One change signed by this hub as the roaming network operator at a time: a party added, a key replaced,
        /// the operator renamed.
        /// </summary>
        private readonly Lock networkOperatorLock = new ();

        #endregion

        #region Properties

        /// <summary>
        /// The roaming network operator this hub is, with its keys: the operator of every roaming network made here.
        /// </summary>
        public HubRoamingNetworkOperator  NetworkOperator    { get; private set; } = default!;

        #endregion


        #region (private) BuildNetworkOperator()

        /// <summary>
        /// The roaming network operator this hub is: read back, or made at the first start.
        /// </summary>
        private void BuildNetworkOperator()
        {

            var directory = Path.Combine(Path.GetDirectoryName(ConfigFile.Path) ?? ".", HubRoamingNetworkOperator.DirectoryName);

            NetworkOperator = HubRoamingNetworkOperator.OpenOrCreate(directory,
                                                                     ConfigurationDocument[HubRoamingNetworkOperator.ConfigurationSection] as JObject,
                                                                     Complain: problem => Log.Warning(problem, "poi", "security"));

            if (NetworkOperator.IsNew)
                Log.Notice($"This hub is the roaming network operator '{NetworkOperator.Id}' now: its signing key {NetworkOperator.SigningKey.Id[..16]}… " +
                           $"and its identity key {NetworkOperator.IdentityKey.Id[..16]}… were made in '{directory}'. Keep a copy of them where nobody else " +
                            "can read it: without its identity key, the keys of the roaming networks it operates can never be replaced.",
                           "poi", "security");

            else
                Log.Info($"This hub is the roaming network operator '{NetworkOperator.Id}', its keys in '{directory}'" +
                         (NetworkOperator.KeptKeyIds.Count > 0 ? $", {NetworkOperator.KeptKeyIds.Count} older key(s) kept for the roaming networks that still name them." : "."),
                         "poi");

        }

        #endregion

        #region AddParty(RoamingNetworkId, EntityType, JSON)

        /// <summary>
        /// Add a party - a charging station operator, an e-mobility provider, a grid operator, a parking operator, a
        /// charging station or energy meter manufacturer, a transparency software manufacturer or a conformity assessment
        /// body - to a roaming network this hub operates, alone or as one of the holders of the keys of its operator,
        /// whether it made the roaming network or follows it (SHAREHOLDERS.md, phase 7.3): a
        /// change set this hub signs as its roaming network operator, which waits for the signatures of the identity keys of
        /// the party, as the proof that it holds them, and is committed once they came
        /// (POST ~/poi/RNs/{RN_Id}/history/changeSets/pending/{changeSetId}/signatures); one of a grid operator or a
        /// conformity assessment body without keys is committed at once. Where several hold the keys of the operator it
        /// waits for the others as well, at every one of their hubs.
        /// </summary>
        /// <remarks>
        /// The party is given as POI 3 writes it, without anything it holds: {"@id", "name"?, ..., "signingKeys",
        /// "identityKeys"}, its keys the public ones, each as POI 3 writes it or the Base64 of its COSE key alone.
        /// A grid operator or a conformity assessment body may come without keys: it does not take part, and this hub signs
        /// in its place, e.g. the certificates of the body (AddTransparencySoftwareCertificate).
        /// Its data is its own to add afterwards, with change sets it signs: of a manufacturer of charging stations or energy
        /// meters its models, which the stations and meters of the charging station operators name.
        /// </remarks>
        /// <param name="RoamingNetworkId">The roaming network.</param>
        /// <param name="EntityType">The entity type of the party, e.g. ChargingStationOperator.</param>
        /// <param name="JSON">The party.</param>
        public RoamingNetworkPartyAddition AddParty(RoamingNetwork_Id  RoamingNetworkId,
                                                    String             EntityType,
                                                    JObject            JSON)

            => ToldToTheOthers(RoamingNetworkId, AddPartyHere(RoamingNetworkId, EntityType, JSON));

        private RoamingNetworkPartyAddition AddPartyHere(RoamingNetwork_Id  RoamingNetworkId,
                                                         String             EntityType,
                                                         JObject            JSON)
        {

            lock (networkOperatorLock)
            {

                #region What it must be

                if (!PartyTypes.Values.Contains(EntityType))
                    return Invalid($"A party is one of {String.Join(", ", PartyTypes.Values)}, not '{EntityType}'.");

                if (!POI.TryGetRoamingNetworkHistory(RoamingNetworkId, out var history))
                    return new (RoamingNetworkPartyStatus.UnknownRoamingNetwork, $"This hub serves no roaming network '{RoamingNetworkId}'.");

                var network = history.Head.RoamingNetwork;

                if (NetworkOperator.SigningKeyIdIn(network) is null)
                    return new (RoamingNetworkPartyStatus.NotOperatedHere,
                                $"The roaming network '{RoamingNetworkId}' is operated by " +
                                (network.Operator is not null ? $"'{network.Operator.Id}'" : "nobody") +
                                $", and this hub, '{NetworkOperator.Id}', holds no key of it: its operator adds its parties.");

                if (JSON["@id"] is not JValue { Type: JTokenType.String } idJSON || String.IsNullOrWhiteSpace(idJSON.Value<String>()))
                    return Invalid($"A {EntityType} needs an identification, '@id'.");

                var id        = idJSON.Value<String>()!.Trim();
                var party     = (JObject) JSON.DeepClone();
                party["@id"]  = id;

                #endregion

                #region Its keys: public ones only

                var withoutKeys = EntityType is nameof(GridOperator) or nameof(ConformityAssessmentBody) &&
                                  party[POIPartyKeys.SigningKeysProperty]  is null &&
                                  party[POIPartyKeys.IdentityKeysProperty] is null;

                if (!withoutKeys)
                {

                    if (!TryParsePublicKeys(party[POIPartyKeys.SigningKeysProperty],  "signing key",  out var signingKeys,  out var keysError) ||
                        !TryParsePublicKeys(party[POIPartyKeys.IdentityKeysProperty], "identity key", out var identityKeys, out keysError))
                    {
                        return Invalid($"The {EntityType} '{id}' can not be added: {keysError}");
                    }

                    party[POIPartyKeys.SigningKeysProperty]   = new JArray(signingKeys. Select(key => key.ToJSON(Embedded: true)));
                    party[POIPartyKeys.IdentityKeysProperty]  = new JArray(identityKeys.Select(key => key.ToJSON(Embedded: true)));

                }

                #endregion

                if (network.TryGetParty(new POIPartyId(EntityType, id), out _))
                    return new (RoamingNetworkPartyStatus.Exists, $"The roaming network '{RoamingNetworkId}' has a {EntityType} '{id}' already.");

                return SignedAndCoSigned(history, network, EntityType, id, party, " It adds its data now, with change sets it signs.");

            }

            static RoamingNetworkPartyAddition Invalid(String Message)
                => new (RoamingNetworkPartyStatus.Invalid, Message);

        }

        #endregion

        #region AddTransparencySoftwareCertificate(RoamingNetworkId, ConformityAssessmentBodyId, JSON)

        /// <summary>
        /// Add a transparency software certificate of a conformity assessment body that does not take part, without keys,
        /// to a roaming network this hub operates, alone or as one of the holders of the keys of its operator: this
        /// hub signs it in the place of the body, as its roaming network operator, and commits it at once; where
        /// several hold the keys of the operator it waits for the others, at every one of their hubs. A body with keys
        /// signs its certificates itself, with change sets it submits.
        /// </summary>
        /// <remarks>
        /// The certificate is given as POI 3 writes it: {"@id", "chargingStationModel", "chargingStationModelVersion",
        /// "verifiedTransparencySoftwareIds", "compatibleTransparencySoftwareIds", "legislation"?, ...}. It is a statement of
        /// the roaming network operator then, not of the body, until the body gets keys, and says so: this hub gives it
        /// "statedBy": "roamingNetworkOperator" where it names none (SPECIFICATION.md of WWCP POI, section 4.1).
        /// </remarks>
        /// <param name="RoamingNetworkId">The roaming network.</param>
        /// <param name="ConformityAssessmentBodyId">The conformity assessment body that issued it.</param>
        /// <param name="JSON">The certificate.</param>
        public RoamingNetworkPartyAddition AddTransparencySoftwareCertificate(RoamingNetwork_Id  RoamingNetworkId,
                                                                              String             ConformityAssessmentBodyId,
                                                                              JObject            JSON)

            => ToldToTheOthers(RoamingNetworkId, AddTransparencySoftwareCertificateHere(RoamingNetworkId, ConformityAssessmentBodyId, JSON));

        private RoamingNetworkPartyAddition AddTransparencySoftwareCertificateHere(RoamingNetwork_Id  RoamingNetworkId,
                                                                                   String             ConformityAssessmentBodyId,
                                                                                   JObject            JSON)
        {

            lock (networkOperatorLock)
            {

                if (!POI.TryGetRoamingNetworkHistory(RoamingNetworkId, out var history))
                    return new (RoamingNetworkPartyStatus.UnknownRoamingNetwork, $"This hub serves no roaming network '{RoamingNetworkId}'.");

                var network = history.Head.RoamingNetwork;

                if (NetworkOperator.SigningKeyIdIn(network) is null)
                    return new (RoamingNetworkPartyStatus.NotOperatedHere,
                                $"The roaming network '{RoamingNetworkId}' is operated by " +
                                (network.Operator is not null ? $"'{network.Operator.Id}'" : "nobody") +
                                $", and this hub, '{NetworkOperator.Id}', holds no key of it.");

                if (!ConformityAssessmentBody_Id.TryParse(ConformityAssessmentBodyId, out var bodyId) ||
                    !network.TryGetConformityAssessmentBodyById(bodyId, out var body))
                {
                    return new (RoamingNetworkPartyStatus.UnknownRoamingNetwork, $"The roaming network '{RoamingNetworkId}' has no conformity assessment body '{ConformityAssessmentBodyId}'.");
                }

                if (!body.SigningKeys.IsDefaultOrEmpty)
                    return new (RoamingNetworkPartyStatus.Invalid,
                                $"The conformity assessment body '{body.Id}' takes part, with keys of its own: it signs its certificates itself, with change sets it submits.");

                // Stated in the place of the body: it says so.
                var stated = (JObject) JSON.DeepClone();

                if (!stated.ContainsKey(ConformityCertificate.PropertyKeys.StatedBy))
                    stated.Add(ConformityCertificate.PropertyKeys.StatedBy, ConformityCertificate.RoamingNetworkOperator);

                if (!ConformityCertificate.TryParse(stated, out var certificate, out var parseError))
                    return new (RoamingNetworkPartyStatus.Invalid, $"The certificate can not be added: {parseError}");

                if (network.TryGetConformityCertificateById(certificate.Id, out _))
                    return new (RoamingNetworkPartyStatus.Exists, $"The roaming network '{RoamingNetworkId}' has the transparency software certificate '{certificate.Id}' already.");

                RoamingNetworkChangeSet changeSet;

                try
                {
                    changeSet = SignedAsItsOperator(
                                    network,
                                    network.CreateChangeSet(
                                        [ RoamingNetworkChange.Add(certificate, body.Id) ],
                                        Description: new ImmutableI18NString(I18NString.Create(Languages.en, $"The transparency software certificate '{certificate.Id}' of the conformity assessment body '{body.Id}', signed in its place by its roaming network operator '{network.Operator!.Id}'."))
                                    )
                                );
                }
                catch (Exception e)
                {
                    return new (RoamingNetworkPartyStatus.Invalid, $"The certificate '{certificate.Id}' can not be added: {e.Message}");
                }

                // Committed at once where this hub decides alone; where several hold the keys of the operator, it
                // waits for the others.
                var result = history.CoSign(changeSet);

                if (result.Status == RoamingNetworkCoSigningStatus.Pending)
                    return new (RoamingNetworkPartyStatus.Pending,
                                $"The transparency software certificate '{certificate.Id}' of the conformity assessment body '{body.Id}' is added to the roaming network '{RoamingNetworkId}' " +
                                $"once the other holders of the keys of its operator signed the change set '{changeSet.Id}', '{CommandLine.RoamingNetworksCommand.CommandName} {RoamingNetworkId} approve {changeSet.Id}' at their hubs. Signed by this hub, it waits until then.",
                                ChangeSet:  result.ChangeSet ?? changeSet,
                                Missing:    result.Missing);

                if (!result.IsCommitted || result.Commit is null)
                    return new (RoamingNetworkPartyStatus.Refused, $"The certificate '{certificate.Id}' was not added: {result.ErrorResponse}");

                return new (RoamingNetworkPartyStatus.Added,
                            $"The transparency software certificate '{certificate.Id}' of the conformity assessment body '{body.Id}' was added to the roaming network '{RoamingNetworkId}', " +
                            $"at revision {result.Commit.Revision}, commit {result.Commit.Id}, signed by this hub in the place of the body. Energy meters may name it now.",
                            result.Commit);

            }

        }

        #endregion

        #region SetAccreditations(RoamingNetworkId, CalibrationLaboratoryId, JSON)

        /// <summary>
        /// The accreditations of a calibration laboratory of a roaming network this hub operates, all of them, in the place
        /// of those it has: what it is accredited for, by which accreditation body, under which number, for which types of
        /// items, from when until when. They are the roaming network operator's, which vets the laboratory against the
        /// register of the accreditation body, also once the laboratory has keys (SPECIFICATION.md of WWCP POI, 4.1).
        /// Signed by this hub as the roaming network operator: committed at once, or waiting for the other holders of its
        /// keys where the roaming network takes more of them.
        /// </summary>
        /// <remarks>
        /// An accreditation ended keeps its place with a validUntil before now: the certificates signed while it held stay
        /// valid. One removed is gone, and so are they, as their code names no accreditation any more.
        /// </remarks>
        /// <param name="RoamingNetworkId">The roaming network.</param>
        /// <param name="CalibrationLaboratoryId">The calibration laboratory.</param>
        /// <param name="JSON">Its accreditations, as POI 3 writes them; none removes them.</param>
        public RoamingNetworkPartyAddition SetAccreditations(RoamingNetwork_Id  RoamingNetworkId,
                                                             String             CalibrationLaboratoryId,
                                                             JArray             JSON)

            => ToldToTheOthers(RoamingNetworkId, SetAccreditationsHere(RoamingNetworkId, CalibrationLaboratoryId, JSON));

        private RoamingNetworkPartyAddition SetAccreditationsHere(RoamingNetwork_Id  RoamingNetworkId,
                                                                  String             CalibrationLaboratoryId,
                                                                  JArray             JSON)
        {

            lock (networkOperatorLock)
            {

                if (!POI.TryGetRoamingNetworkHistory(RoamingNetworkId, out var history))
                    return new (RoamingNetworkPartyStatus.UnknownRoamingNetwork, $"This hub serves no roaming network '{RoamingNetworkId}'.");

                var network = history.Head.RoamingNetwork;

                if (NetworkOperator.SigningKeyIdIn(network) is null)
                    return new (RoamingNetworkPartyStatus.NotOperatedHere,
                                $"The roaming network '{RoamingNetworkId}' is operated by " +
                                (network.Operator is not null ? $"'{network.Operator.Id}'" : "nobody") +
                                $", and this hub, '{NetworkOperator.Id}', holds no key of it: its operator states the accreditations of its calibration laboratories.");

                if (!CalibrationLaboratory_Id.TryParse(CalibrationLaboratoryId, out var laboratoryId) ||
                    !network.TryGetCalibrationLaboratoryById(laboratoryId, out var laboratory))
                {
                    return new (RoamingNetworkPartyStatus.UnknownRoamingNetwork, $"The roaming network '{RoamingNetworkId}' has no calibration laboratory '{CalibrationLaboratoryId}'.");
                }

                #region Its accreditations: each readable, none twice, none of another laboratory

                var accreditations = new List<Accreditation>();

                for (var index = 0; index < JSON.Count; index++)
                {

                    if (JSON[index] is not JObject accreditationJSON)
                        return Invalid($"The accreditation {index + 1} of the calibration laboratory '{laboratory.Id}' must be a JSON object!");

                    if (!Accreditation.TryParse(accreditationJSON, out var accreditation, out var parseError))
                        return Invalid($"The accreditation {index + 1} of the calibration laboratory '{laboratory.Id}' can not be read: {parseError}");

                    accreditations.Add(accreditation);

                }

                if (Accreditation.Duplicate(accreditations) is Accreditation twice)
                    return Invalid($"The calibration laboratory '{laboratory.Id}' can not hold the accreditation '{twice.Number}' of '{twice.AccreditationBody}' twice!");

                foreach (var other in network.CalibrationLaboratories)
                {

                    if (other.Id == laboratory.Id)
                        continue;

                    foreach (var accreditation in accreditations)
                        if (other.Accreditations.Any(held => held.SameAs(accreditation)))
                            return new (RoamingNetworkPartyStatus.Exists,
                                        $"The accreditation '{accreditation.Number}' of '{accreditation.AccreditationBody}' is held by the calibration laboratory '{other.Id}' of the roaming network '{RoamingNetworkId}' already.");

                }

                #endregion

                var oldValue = laboratory.ToJSON(Embedded: true)[CalibrationLaboratory.PropertyKeys.Accreditations] ?? JValue.CreateNull();
                var newValue = new JArray(accreditations.Select(accreditation => accreditation.ToJSON()));

                if (accreditations.Count == 0 ? oldValue.Type == JTokenType.Null : JToken.DeepEquals(oldValue, newValue))
                    return new (RoamingNetworkPartyStatus.Exists, $"The calibration laboratory '{laboratory.Id}' has these accreditations already.");

                RoamingNetworkChangeSet changeSet;

                try
                {
                    changeSet = SignedAsItsOperator(
                                    network,
                                    network.CreateChangeSet(
                                        [ accreditations.Count == 0
                                              ? RoamingNetworkChange.RemoveProperty(laboratory, CalibrationLaboratory.PropertyKeys.Accreditations, oldValue)
                                              : RoamingNetworkChange.UpdateProperty(laboratory, CalibrationLaboratory.PropertyKeys.Accreditations, oldValue, newValue) ],
                                        Description: new ImmutableI18NString(I18NString.Create(Languages.en, $"The accreditations of the calibration laboratory '{laboratory.Id}', stated by its roaming network operator '{network.Operator!.Id}'."))
                                    )
                                );
                }
                catch (Exception e)
                {
                    return Invalid($"The accreditations of the calibration laboratory '{laboratory.Id}' can not be changed: {e.Message}");
                }

                var result = history.CoSign(changeSet);

                if (result.Status == RoamingNetworkCoSigningStatus.Pending)
                    return new (RoamingNetworkPartyStatus.Pending,
                                $"The accreditations of the calibration laboratory '{laboratory.Id}' change once the other holders of the keys of the roaming network operator signed the change set '{changeSet.Id}'. " +
                                "Signed by this hub, it waits until then.",
                                ChangeSet:  result.ChangeSet ?? changeSet,
                                Missing:    result.Missing);

                if (!result.IsCommitted || result.Commit is null)
                    return new (RoamingNetworkPartyStatus.Refused, $"The accreditations of the calibration laboratory '{laboratory.Id}' were not changed: {result.ErrorResponse}");

                return new (RoamingNetworkPartyStatus.Added,
                            $"The calibration laboratory '{laboratory.Id}' of the roaming network '{RoamingNetworkId}' has {(accreditations.Count == 0 ? "no accreditations" : accreditations.Count == 1 ? "one accreditation" : $"{accreditations.Count} accreditations")} now, " +
                            $"at revision {result.Commit.Revision}, commit {result.Commit.Id}.",
                            result.Commit);

            }

            static RoamingNetworkPartyAddition Invalid(String Message)
                => new (RoamingNetworkPartyStatus.Invalid, Message);

        }

        #endregion

        #region (private) SignedAsItsOperator(Network, ChangeSet) / ToldToTheOthers(RoamingNetworkId, Addition)

        /// <summary>
        /// The given change set signed with the signing key of this hub the given roaming network names for its
        /// operator: the operator this hub is, or one it holds keys of with others, whoever made the roaming network.
        /// </summary>
        private RoamingNetworkChangeSet SignedAsItsOperator(RoamingNetwork           Network,
                                                            RoamingNetworkChangeSet  ChangeSet)

            => NetworkOperator.Operates(Network)
                   ? NetworkOperator.Sign             (Network,   ChangeSet)
                   : NetworkOperator.SignAsShareholder(ChangeSet, POIKeyKind.Signing, Network);

        /// <summary>
        /// What was added or waits in the copy of a roaming network followed goes to the other holders' hubs at once,
        /// not waited for (SHAREHOLDERS.md, phase 7.3). Where this hub made the roaming network, they are told, and ask.
        /// </summary>
        private RoamingNetworkPartyAddition ToldToTheOthers(RoamingNetwork_Id            RoamingNetworkId,
                                                            RoamingNetworkPartyAddition  Addition)
        {

            if (Addition.Status is RoamingNetworkPartyStatus.Added or RoamingNetworkPartyStatus.Pending)
            {

                FollowedRoamingNetwork? network;

                lock (poiLock)
                    followed.TryGetValue(RoamingNetworkId, out network);

                if (network is not null)
                    _ = Task.Run(async () => {
                            try
                            {
                                await ExchangePending(network);
                            }
                            catch (Exception e)
                            {
                                Log.Exception(e, $"The roaming network '{RoamingNetworkId}': what was added here could not be told to the other holders' hubs.", "poi", "shareholders");
                            }
                        });

            }

            return Addition;

        }

        #endregion

        #region (private) SignedAndCoSigned(History, Network, EntityType, Id, Entity, Then)

        /// <summary>
        /// The change set adding the given party or manufacturer, signed by this hub as the roaming network operator, while
        /// the operator is locked: committed at once, or waiting for the signatures of the identity keys it names, as the
        /// proof that it holds them.
        /// </summary>
        /// <param name="Then">What to tell once it was added.</param>
        private RoamingNetworkPartyAddition SignedAndCoSigned(RoamingNetworkHistory  History,
                                                              RoamingNetwork         Network,
                                                              String                 EntityType,
                                                              String                 Id,
                                                              JObject                Entity,
                                                              String                 Then)
        {

            var roamingNetworkId = Network.Id;

            RoamingNetworkChangeSet changeSet;

            try
            {
                changeSet = SignedAsItsOperator(
                                Network,
                                Network.CreateChangeSet(
                                    [ RoamingNetworkChange.Add(EntityType, Id, Entity) ],
                                    Description: new ImmutableI18NString(I18NString.Create(Languages.en, $"The {EntityType} '{Id}' added by its roaming network operator '{Network.Operator!.Id}'."))
                                )
                            );
            }
            catch (Exception e)
            {
                return new (RoamingNetworkPartyStatus.Invalid, $"The {EntityType} '{Id}' can not be added: {e.Message}");
            }

            // It waits for the signatures of the identity keys it names; one without any is committed now.
            var result = History.CoSign(changeSet);

            if (result.Status == RoamingNetworkCoSigningStatus.Pending)
                return new (RoamingNetworkPartyStatus.Pending,
                            $"The {EntityType} '{Id}' is added to the roaming network '{roamingNetworkId}' once it signed the change set '{changeSet.Id}' with each of its identity keys, " +
                            $"as the proof that it holds them: POST /poi/RNs/{roamingNetworkId}/history/changeSets/pending/{changeSet.Id}/signatures. Signed by this hub, it waits until then.",
                            ChangeSet:  result.ChangeSet ?? changeSet,
                            Missing:    result.Missing);

            if (!result.IsCommitted || result.Commit is null)
                return new (RoamingNetworkPartyStatus.Refused, $"The {EntityType} '{Id}' was not added: {result.ErrorResponse}");

            return new (RoamingNetworkPartyStatus.Added,
                        $"The {EntityType} '{Id}' was added to the roaming network '{roamingNetworkId}', at revision {result.Commit.Revision}, commit {result.Commit.Id}." + Then,
                        result.Commit);

        }

        #endregion

    }

}
