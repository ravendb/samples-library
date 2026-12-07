using System;
using System.Collections.Generic;
using System.IO;
using CsvHelper;
using Microsoft.Extensions.Logging;
using Raven.Client.Documents.BulkInsert;
using Raven.Client.Documents.Operations;
using Raven.Client.Documents.Queries;
using Raven.Migrations;
using RavenDB.Samples.Library.Model;

namespace RavenDB.Samples.Library.Seeder.Migrations;

[Migration(1)]
public sealed class ImportGoodBooks : Migration
{
    public override void Up()
    {
        var asm = typeof(ImportGoodBooks).Assembly;
        var name = asm.GetManifestResourceNames().Single(name => name.Contains("books_enriched.csv"));
        using var stream = asm.GetManifestResourceStream(name);

        var csvOptions = new CsvReaderOptions
        {
            // CsvHelper 34 recovers from bad quoting and returns "" for missing fields by
            // default, matching the old BadDataFound = null / MissingFieldFound = null settings.
            TrimWhitespace = true
        };

        using var reader = new StreamReader(stream!);
        using var csv = CsvReader.Create(reader, csvOptions);

        // Resolving the column indices reads the header row.
        int goodreadsBookIdColumn, workIdColumn, descriptionColumn, isbnColumn, authorsColumn,
            titleColumn, languageCodeColumn, imageUrlColumn, smallImageUrlColumn;
        try
        {
            goodreadsBookIdColumn = csv.GetFieldIndex("goodreads_book_id");
            workIdColumn = csv.GetFieldIndex("work_id");
            descriptionColumn = csv.GetFieldIndex("description");
            isbnColumn = csv.GetFieldIndex("isbn");
            authorsColumn = csv.GetFieldIndex("authors");
            titleColumn = csv.GetFieldIndex("title");
            languageCodeColumn = csv.GetFieldIndex("language_code");
            imageUrlColumn = csv.GetFieldIndex("image_url");
            smallImageUrlColumn = csv.GetFieldIndex("small_image_url");
        }
        catch (KeyNotFoundException ex)
        {
            throw new InvalidOperationException("The GoodBooks dataset does not contain the expected header row.", ex);
        }
        
        var authorsByName = new Dictionary<string, Author>(StringComparer.OrdinalIgnoreCase);
        var nextAuthorId = 1;
        var random = new Random(42);
        
        using var bulkInsert = DocumentStore.BulkInsert();

        // ID prefixes
        var conventions = DocumentStore.Conventions;
        var collections = new
        {
            books = conventions.GetCollectionName(typeof(Book)),
            authors = conventions.GetCollectionName(typeof(Author)),
            editions = conventions.GetCollectionName(typeof(BookEdition)),
            bookCopies = conventions.GetCollectionName(typeof(BookCopy))
        };

        while (csv.Read())
        {
            var goodreadsBookId = csv.Parse<long>(goodreadsBookIdColumn);
            var workId = csv.Parse<long>(workIdColumn);
            var description = csv.GetString(descriptionColumn);
            var isbn = csv.GetString(isbnColumn);
            var authorsRaw = csv.GetString(authorsColumn);
            var title = csv.GetString(titleColumn);
            var languageCode = csv.GetString(languageCodeColumn);
            var imageUrl = csv.GetString(imageUrlColumn);
            var smallImageUrl = csv.GetString(smallImageUrlColumn);
        
            var authorFullName = ExtractPrimaryAuthor(authorsRaw);
            var author = GetOrCreateAuthor(authorFullName, authorsByName, collections.authors, ref nextAuthorId, bulkInsert);

            var bookTitle = string.IsNullOrWhiteSpace(title) ? $"Book #{workId}" : title;
        
            var book = new Book
            {
                Id = $"{collections.books}/{workId}",
                Title = bookTitle,
                AuthorId = author.Id,
                Description = description,
            };
        
            bulkInsert.Store(book);
        
            var edition = new BookEdition
            {
                Id = $"{collections.editions}/{goodreadsBookId}",
                BookId = book.Id,
                Title = bookTitle,
                Isbn = string.IsNullOrWhiteSpace(isbn) ? null : isbn,
                LanguageCode = string.IsNullOrWhiteSpace(languageCode) ? null : languageCode,
                ImageUrl = string.IsNullOrWhiteSpace(imageUrl) ? null : imageUrl,
                SmallImageUrl = string.IsNullOrWhiteSpace(smallImageUrl) ? null : smallImageUrl
            };
        
            bulkInsert.Store(edition);
        
            var copiesCount = random.Next(1, 6);
            for (var copyNumber = 1; copyNumber <= copiesCount; copyNumber++)
            {
                var copy = new BookCopy
                {
                    Id = $"{collections.bookCopies}/{workId}-{copyNumber}",
                    BookEditionId = edition.Id,
                    BookId = book.Id
                };
        
                bulkInsert.Store(copy);
            }
        }
    }

    public override void Down()
    {
        DocumentStore.Operations.Send(new DeleteByQueryOperation(new IndexQuery { Query = "from Books" }));
        DocumentStore.Operations.Send(new DeleteByQueryOperation(new IndexQuery { Query = "from BookEditions" }));
        DocumentStore.Operations.Send(new DeleteByQueryOperation(new IndexQuery { Query = "from BookCopies" }));
        DocumentStore.Operations.Send(new DeleteByQueryOperation(new IndexQuery { Query = "from Authors" }));
    }

    private static Author GetOrCreateAuthor(
        string fullName,
        IDictionary<string, Author> authorsByName,
        string collectionName,
        ref int nextAuthorId,
        BulkInsertOperation bulkInsert)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            fullName = "Unknown Author";
        }

        if (authorsByName.TryGetValue(fullName, out var existing))
        {
            return existing;
        }

        var (firstName, lastName) = SplitAuthorName(fullName);

        var author = new Author
        {
            Id = $"{collectionName}/{nextAuthorId++}",
            FirstName = firstName,
            LastName = lastName
        };

        bulkInsert.Store(author);
        authorsByName[fullName] = author;

        return author;
    }

    private static string ExtractPrimaryAuthor(string? authorsRaw)
    {
        if (string.IsNullOrWhiteSpace(authorsRaw))
        {
            return "Unknown Author";
        }

        var authors = authorsRaw
            .Split([',', '[', ']', '\''], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return authors.Length == 0 ? "Unknown Author" : authors[0].Replace("[", "").Replace("]", "").Trim();
    }

    private static (string FirstName, string LastName) SplitAuthorName(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0)
        {
            return (fullName, string.Empty);
        }

        if (parts.Length == 1)
        {
            return (parts[0], string.Empty);
        }

        var firstName = string.Join(' ', parts[..^1]);
        var lastName = parts[^1];

        return (firstName, lastName);
    }
}