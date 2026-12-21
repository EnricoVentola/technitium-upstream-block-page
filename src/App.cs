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

            // Quad9 signals a block with NX
