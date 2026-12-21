// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Enrico Ventola

using DnsServerCore.ApplicationCommon;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;
using TechnitiumLibrary.Net.Dns;
using TechnitiumLibrary.Net.Dns.ResourceRecords;

namespace UpstreamBlockPage
{
    public sealed class App : IDnsApplication, IDnsPostProcessor
    {
        // Settings are replaced as a whole, so a config change never races a query in progress.
        sealed record Settings(bool Enabled, IPAddress[] Addresses, uint Ttl);

        volatile Settings _settings = new Settings(false, Array.Empty<IPAddress>(), 30);

        public Task InitializeAsync(IDnsServer dnsServer, string config)
        {
            using JsonDocument doc = JsonDocument.Parse(config);
            JsonElement root = doc.RootElement;

            bool enabled = !root.TryGetProperty("enabled", out JsonElement e) || e.GetBoolean();

            uint ttl = 30;
            if (root.TryGetProperty("ttl", out JsonElement t))
                ttl = t.GetUInt32();

            List<IPAddress> addresses = new List<IPAddress>();
            if (root.TryGetProperty("blockPageAddresses", out JsonElement list))
            {
                foreach (JsonElement item in list.EnumerateArray())
                {
                    string value = item.GetString();
                    if (!IPAddress.TryParse(value, out IPAddress ip))
                        throw new FormatException("blockPageAddresses: '" + value + "' is not a valid IP address.");

                    addresses.Add(ip);
                }
            }

            _settings = new Settings(enabled, addresses.ToArray(), ttl);
            return Task.CompletedTask;
        }

        public Task<DnsDatagram> PostProcessAsync(DnsDatagram request, IPEndPoint remoteEP, DnsTransportProtocol protocol, DnsDatagram response)
        {
            Settings s = _settings;

            if (!s.Enabled || s.Addresses.Length == 0)
                return Task.FromResult(response);

            // Leave DNSSEC-aware clients alone: a rewritten answer would not validate.
            if (request.DnssecOk || request.OPCODE != DnsOpcode.StandardQuery || request.Question.Count != 1)
                return Task.FromResult(response);

            // Quad9 signals a block with NXDOMAIN and an empty authority section.
            // A genuine NXDOMAIN carries the zone's SOA record in the authority section.
            if (response.RCODE != DnsResponseCode.NxDomain || response.Authority.Count != 0)
                return Task.FromResult(response);

            // Local blocks already go to the block page; local zones are never rewritten.
            if (response.AuthoritativeAnswer ||
                (response.Tag is DnsServerResponseType tag && (tag == DnsServerResponseType.Blocked || tag == DnsServerResponseType.Authoritative)))
                return Task.FromResult(response);

            DnsQuestionRecord question = request.Question[0];
            if (question.Class != DnsClass.IN)
                return Task.FromResult(response);

            // Answer for the last name in any CNAME chain.
            string name = question.Name;
            List<DnsResourceRecord> answer = new List<DnsResourceRecord>(response.Answer);
            foreach (DnsResourceRecord record in response.Answer)
            {
                if (record.RDATA is DnsCNAMERecordData cname)
                    name = cname.Domain;
            }

            // A and AAAA get the block page address. Other types get an empty NOERROR,
            // so the client still tries A and AAAA instead of treating the name as missing.
            foreach (IPAddress ip in s.Addresses)
            {
                if ((question.Type == DnsResourceRecordType.A) && (ip.AddressFamily == AddressFamily.InterNetwork))
                    answer.Add(new DnsResourceRecord(name, DnsResourceRecordType.A, DnsClass.IN, s.Ttl, new DnsARecordData(ip)));
                else if ((question.Type == DnsResourceRecordType.AAAA) && (ip.AddressFamily == AddressFamily.InterNetworkV6))
                    answer.Add(new DnsResourceRecord(name, DnsResourceRecordType.AAAA, DnsClass.IN, s.Ttl, new DnsAAAARecordData(ip)));
            }

            // The answer is marked authoritative so that DNS Rebinding Protection,
            // which skips authoritative answers, does not strip a private block page IP.
            return Task.FromResult(new DnsDatagram(response.Identifier, true, response.OPCODE, true, false, response.RecursionDesired, true, false, response.CheckingDisabled, DnsResponseCode.NoError, response.Question, answer, null, response.Additional) { Tag = DnsServerResponseType.UpstreamBlocked });
        }

        public void Dispose()
        { }

        public string Description
        { get { return "Sends domains blocked by an upstream resolver such as Quad9 to the block page, instead of returning NXDOMAIN."; } }
    }
}
