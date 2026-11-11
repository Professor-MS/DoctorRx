using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DoctorRx.Application.Common;
using DoctorRx.Application.DTOs;
using DoctorRx.Domain.Entities;
using DoctorRx.Domain.Enums;
using DoctorRx.Domain.Models;
using DoctorRx.Domain.ValueObjects;
using DoctorRx.Infrastructure.Data;
using DoctorRx.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace DoctorRx.Tests;

public class SearchStrategyParityTests : IDisposable
{
    private readonly string _testDir;
    private readonly string _dbPath;
    private readonly DoctorRxDbContext _context;

    public SearchStrategyParityTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "DoctorRx_Parity_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testDir);
        _dbPath = Path.Combine(_testDir, "parity.db");

        var connString = $"Data Source={_dbPath}";
        var options = new DbContextOptionsBuilder<DoctorRxDbContext>()
            .UseSqlite(connString)
            .Options;

        _context = new DoctorRxDbContext(options);
        _context.Database.Migrate();

        _context.AppMetas.Add(new AppMeta { Key = "PrescriptionSearchIndexVersion", Value = "1", UpdatedAtUtc = DateTime.UtcNow });
        _context.SaveChanges();

        SeedData();
    }

    private void SeedData()
    {
        var doc = new Doctor
        {
            Name = "Dr. Parity",
            Qualification = "MBBS",
            RegistrationNumber = "PAR-001",
            Specialization = "General",
            ClinicName = "Parity Clinic",
            IsActive = true
        };
        _context.Doctors.Add(doc);

        var p1 = new Patient { RecordNumber = "P-001", Name = "Muhammad Bilal", NormalizedName = "muhammad bilal", DateOfBirth = new DateOnly(1990, 1, 1), Gender = Gender.Male, Phone = "03001111111" };
        var p2 = new Patient { RecordNumber = "P-002", Name = "Ayesha Khan", NormalizedName = "ayesha khan", DateOfBirth = new DateOnly(1995, 5, 5), Gender = Gender.Female, Phone = "03002222222" };
        var p3 = new Patient { RecordNumber = "P-003", Name = "Bilal Ahmed", NormalizedName = "bilal ahmed", DateOfBirth = new DateOnly(1985, 3, 3), Gender = Gender.Male, Phone = "03003333333" };
        _context.Patients.AddRange(p1, p2, p3);
        _context.SaveChanges();

        // Seed patient tokens
        foreach (var p in new[] { p1, p2, p3 })
        {
            _context.PatientSearchTokens.AddRange(SearchNormalizer.GeneratePatientTokens(p));
        }
        _context.SaveChanges();

        var baseDate = DateOnly.FromDateTime(DateTime.Today);
        var nowStr = DateTime.UtcNow.ToString("O");

        var conn = (SqliteConnection)_context.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) conn.Open();

        using var rxCmd = conn.CreateCommand();
        rxCmd.CommandText = @"
            INSERT INTO Prescriptions 
            (Id, PrescriptionNumber, PatientId, DoctorId, PrescriptionDate, Doctor_Name, Doctor_Qualification, Doctor_RegistrationNumber, Doctor_Specialization, Doctor_ClinicName, Patient_Name, Patient_Gender, Patient_AgeText, Status, FinalizedAtUtc, AmendmentNumber, Version, CreatedAtUtc, IsSealed)
            VALUES ($id, $num, $patId, $docId, $pDate, 'Dr. Parity', 'MBBS', 'PAR-001', 'General', 'Parity Clinic', $patName, $patGender, '30 yrs', 0, $now, 0, 1, $now, 0);";

        var pId = rxCmd.Parameters.Add("$id", SqliteType.Integer);
        var pNum = rxCmd.Parameters.Add("$num", SqliteType.Text);
        var pPatId = rxCmd.Parameters.Add("$patId", SqliteType.Integer);
        var pDocId = rxCmd.Parameters.Add("$docId", SqliteType.Integer);
        var pDate = rxCmd.Parameters.Add("$pDate", SqliteType.Text);
        var pPatName = rxCmd.Parameters.Add("$patName", SqliteType.Text);
        var pPatGender = rxCmd.Parameters.Add("$patGender", SqliteType.Integer);
        var pNow = rxCmd.Parameters.Add("$now", SqliteType.Text);

        pDocId.Value = doc.Id;
        pNow.Value = nowStr;

        using var medCmd = conn.CreateCommand();
        medCmd.CommandText = @"
            INSERT INTO PrescriptionMedicines
            (PrescriptionId, MedicineName, Form, Strength, Dose, Frequency, Route, Duration, SortOrder, MealRelation)
            VALUES ($rxId, $medName, 'Tablet', '500 mg', '1 tab', 'TDS', 'Oral', '5 days', 1, 0);";
        var pMedRxId = medCmd.Parameters.Add("$rxId", SqliteType.Integer);
        var pMedName = medCmd.Parameters.Add("$medName", SqliteType.Text);

        using var sealCmd = conn.CreateCommand();
        sealCmd.CommandText = "UPDATE Prescriptions SET Status = $status, IsSealed = 1 WHERE Id = $id;";
        var pSealStatus = sealCmd.Parameters.Add("$status", SqliteType.Integer);
        var pSealId = sealCmd.Parameters.Add("$id", SqliteType.Integer);

        using var tokenCmd = conn.CreateCommand();
        tokenCmd.CommandText = @"
            INSERT INTO PrescriptionSearchTokens (PrescriptionId, TokenType, Token)
            VALUES ($rxId, $type, $tok);";
        var pTokRxId = tokenCmd.Parameters.Add("$rxId", SqliteType.Integer);
        var pTokType = tokenCmd.Parameters.Add("$type", SqliteType.Integer);
        var pTokVal = tokenCmd.Parameters.Add("$tok", SqliteType.Text);

        for (int i = 1; i <= 30; i++)
        {
            var pat = (i % 3 == 0) ? p3 : (i % 2 == 0 ? p2 : p1);
            var date = baseDate.AddDays(-i);
            var statusVal = (i % 5 == 0) ? 2 : 1; // 2=Cancelled, 1=Finalized
            var medName = (i % 2 == 0) ? "Amoxicillin" : "Panadol";

            pId.Value = i;
            pNum.Value = $"RX-20261014-{i:D4}";
            pPatId.Value = pat.Id;
            pDate.Value = date.ToString("yyyy-MM-dd");
            pPatName.Value = pat.Name;
            pPatGender.Value = (int)pat.Gender;
            rxCmd.ExecuteNonQuery();

            pMedRxId.Value = i;
            pMedName.Value = medName;
            medCmd.ExecuteNonQuery();

            pSealId.Value = i;
            pSealStatus.Value = statusVal;
            sealCmd.ExecuteNonQuery();

            // Insert tokens: prescription number, patient words, medicine words
            pTokRxId.Value = i;

            pTokType.Value = 0;
            pTokVal.Value = "20261014";
            tokenCmd.ExecuteNonQuery();
            pTokVal.Value = $"{i:D4}";
            tokenCmd.ExecuteNonQuery();

            pTokType.Value = 1;
            foreach (var word in pat.NormalizedName.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                pTokVal.Value = word;
                tokenCmd.ExecuteNonQuery();
            }

            pTokType.Value = 2;
            pTokVal.Value = medName.ToLowerInvariant();
            tokenCmd.ExecuteNonQuery();
        }

        // Seed 250 records sharing token 'largejsonset' to explicitly exercise the >200 json_each branch
        using var jsonSeedCmd = conn.CreateCommand();
        jsonSeedCmd.CommandText = @"
            INSERT INTO Prescriptions (Id, PrescriptionNumber, PatientId, DoctorId, PrescriptionDate, Doctor_Name, Doctor_Qualification, Doctor_RegistrationNumber, Doctor_Specialization, Doctor_ClinicName, Patient_Name, Patient_Gender, Patient_AgeText, Status, FinalizedAtUtc, AmendmentNumber, Version, CreatedAtUtc, IsSealed)
            VALUES ($id, $num, 1, 1, '2026-10-01', 'Dr. Parity', 'MBBS', 'REG-1234', 'GP', 'Clinic', 'Parity Patient', 1, '30 yrs', 1, '2026-10-01T00:00:00Z', 0, 1, '2026-10-01T00:00:00Z', 1);
            INSERT INTO PrescriptionSearchTokens (PrescriptionId, TokenType, Token) VALUES ($id, 2, 'largejsonset');";
        var pJsonId = jsonSeedCmd.Parameters.Add("$id", SqliteType.Integer);
        var pJsonNum = jsonSeedCmd.Parameters.Add("$num", SqliteType.Text);

        for (int i = 101; i <= 350; i++)
        {
            pJsonId.Value = i;
            pJsonNum.Value = $"RX-20261014-{i:D4}";
            jsonSeedCmd.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        _context.Dispose();
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_testDir))
            {
                Directory.Delete(_testDir, recursive: true);
            }
        }
        catch
        {
            // best effort
        }
    }

    private async Task AssertStrategyParityAsync(PrescriptionSearchCriteria criteria)
    {
        var repoSelective = new PrescriptionRepository(_context) { SelectiveThreshold = 5000 };
        var repoCommon = new PrescriptionRepository(_context) { SelectiveThreshold = 0 };

        var resultSelective = await repoSelective.SearchPrescriptionsPagedAsync(criteria);
        var resultCommon = await repoCommon.SearchPrescriptionsPagedAsync(criteria);

        // Assert identical counts
        Assert.Equal(resultSelective.Items.Count, resultCommon.Items.Count);
        Assert.Equal(resultSelective.TotalCount, resultCommon.TotalCount);
        Assert.Equal(resultSelective.IsCountCapped, resultCommon.IsCountCapped);

        // Assert identical items in identical order
        for (int i = 0; i < resultSelective.Items.Count; i++)
        {
            var itemSel = resultSelective.Items[i];
            var itemCom = resultCommon.Items[i];

            Assert.Equal(itemSel.Id, itemCom.Id);
            Assert.Equal(itemSel.PrescriptionNumber, itemCom.PrescriptionNumber);
            Assert.Equal(itemSel.PrescriptionDate, itemCom.PrescriptionDate);
            Assert.Equal(itemSel.PatientName, itemCom.PatientName);
            Assert.Equal(itemSel.Status, itemCom.Status);
        }
    }

    [Fact]
    public async Task Parity_ExactWordSearch()
    {
        await AssertStrategyParityAsync(new PrescriptionSearchCriteria(SearchText: "amoxicillin", PageSize: 50));
    }

    [Fact]
    public async Task Parity_PrefixTokenSearch()
    {
        await AssertStrategyParityAsync(new PrescriptionSearchCriteria(SearchText: "amox", PageSize: 50));
    }

    [Fact]
    public async Task Parity_MultiWordAndSearch()
    {
        await AssertStrategyParityAsync(new PrescriptionSearchCriteria(SearchText: "panadol bilal", PageSize: 50));
    }

    [Fact]
    public async Task Parity_SearchWithPatientFilter()
    {
        await AssertStrategyParityAsync(new PrescriptionSearchCriteria(
            SearchText: "amoxicillin",
            PatientId: 1,
            PageSize: 50));
    }

    [Fact]
    public async Task Parity_SearchWithDateFilter()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        await AssertStrategyParityAsync(new PrescriptionSearchCriteria(
            SearchText: "amoxicillin",
            DatePreset: PrescriptionDatePreset.Custom,
            FromDate: today.AddDays(-20),
            ToDate: today.AddDays(-5),
            PageSize: 50));
    }

    [Fact]
    public async Task Parity_SearchWithStatusFilter()
    {
        await AssertStrategyParityAsync(new PrescriptionSearchCriteria(
            SearchText: "panadol",
            StatusFilter: PrescriptionStatusSearchFilter.Cancelled,
            PageSize: 50));
    }

    [Fact]
    public async Task Parity_CombinedMultiWordDateStatusPatient()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        await AssertStrategyParityAsync(new PrescriptionSearchCriteria(
            SearchText: "bilal panadol",
            StatusFilter: PrescriptionStatusSearchFilter.Issued,
            DatePreset: PrescriptionDatePreset.Custom,
            FromDate: today.AddDays(-25),
            ToDate: today,
            PageSize: 50));
    }

    [Fact]
    public async Task Parity_Over200Matches_JsonEachSubqueryBranch()
    {
        // 'largejsonset' has 250 matches:
        // repoSelective (SelectiveThreshold = 5000) exercises the >200 json_each subquery branch
        // repoCommon (SelectiveThreshold = 0) exercises the non-selective EXISTS scan branch
        await AssertStrategyParityAsync(new PrescriptionSearchCriteria(SearchText: "largejsonset", PageSize: 50));
    }
}
